using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using cznlib.CombatMotion;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace chizuruCharacter.chizuruCharacterCode.Services;

/// <summary>
/// 千鹤角色动画协调器。
/// 
/// 统一管理攻击/Skill 动画锁 + 收尾阶段。
/// 
/// 核心机制：
/// - 全局动画锁确保同一时间只有一个动画系统控制 Spine
/// - 每个时间轴方法只负责"准备→播放→释放锁"，不包含收尾
/// - 释放锁后，Coordinator 检查是否有卡牌在排队
/// - 如果没有排队卡牌 → 触发统一收尾
/// - 如果有排队卡牌 → 跳过收尾，下一张牌直接开始
/// 
/// 衔接优化：
/// - 攻击→Skill 衔接：Skill 跳过准备阶段（PreviousAnimationType == Attack）
/// - Skill→攻击/Skill 衔接：跳过收尾，由队列检测自动处理
/// </summary>
public static class ChizuruAnimationCoordinator
{
    /// <summary>
    /// 当前正在执行的动画类型
    /// </summary>
    public enum AnimationType
    {
        None,
        Attack,
        Skill
    }

    /// <summary>
    /// 收尾类型
    /// </summary>
    public enum FinishingType
    {
        None,           // 不需要收尾
        OffensiveSkill, // 对敌 Skill 收尾（b_idle_to_idle VFX only）
        SelfBuffSkill,  // 自buff Skill 收尾（target VFX + b_idle_to_idle VFX）
        Attack          // 攻击收尾（返回原位+烟雾 + b_idle_to_idle VFX）
    }

    private static AnimationType _currentAnimation = AnimationType.None;
    private static TaskCompletionSource? _animationCompletion;
    private static readonly object _lock = new();

    // 上一个完成的动画类型（由 EndAttack/EndSkill 设置）
    private static AnimationType _previousAnimationType = AnimationType.None;

    // skipReadyPhase 标志：攻击→Skill 衔接时，Skill 跳过准备阶段
    private static bool _skipReadyPhase;

    // 统一收尾相关
    private static FinishingType _pendingFinishingType = FinishingType.None;
    private static WeakRef? _finishingCasterNodeRef;
    // One pending return follows the coordinator's single animation lock.
    private static readonly CznAttackSession Finishing = new(CznChainCards.Attack | CznChainCards.Skill | CznChainCards.Power);
    private static bool _finishingInProgress;
    private static bool _finishingCancelled; // 收尾被取消标志

    /// <summary>
    /// 收尾是否被取消。由 SkillAnimator 的收尾方法在每个 await 点检查。
    /// 当新动画开始时（BeginAttack/BeginSkill），此标志被设为 true。
    /// </summary>
    public static bool IsFinishingCancelled
    {
        get { lock (_lock) { return _finishingCancelled; } }
    }

    /// <summary>
    /// 上一个完成的动画类型
    /// </summary>
    public static AnimationType PreviousAnimationType
    {
        get { lock (_lock) { return _previousAnimationType; } }
    }

    /// <summary>
    /// 读取并重置 skipReadyPhase 标志。
    /// 攻击→Skill 衔接时为 true，Skill 应跳过 idle_to_b_idle + ready 阶段。
    /// </summary>
    public static bool ConsumeSkipReadyPhase()
    {
        lock (_lock)
        {
            var val = _skipReadyPhase;
            _skipReadyPhase = false;
            return val;
        }
    }

    /// <summary>
    /// 检查本机玩家可续接的牌。实际动画收尾按施法者的 NetId 判断。
    /// </summary>
    public static async Task<bool> HasAnyCardInQueueAsync()
    {
        ulong? owner = RunManager.Instance?.NetService?.NetId;
        bool result = Finishing.CanChain(GetQueuedAction(owner));
        if (!result)
        {
            // 二次检查：等待 100ms 后再检查一次，覆盖"稍有延迟"的连续出牌场景
            await Task.Delay(100);
            result = Finishing.CanChain(GetQueuedAction(owner));
        }
        return result;
    }

    private static CznQueuedActionKind GetQueuedAction(ulong? owner)
    {
        try
        {
            var manager = RunManager.Instance;
            var actionQueueSet = manager?.ActionQueueSet;
            if (actionQueueSet == null || actionQueueSet.IsEmpty) return CznQueuedActionKind.None;

            return CznCombatQueue.ClassifyReady(actionQueueSet.GetReadyAction(), owner);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruAnimationCoordinator] HasAnyCardInQueue error: {ex.Message}");
            return CznQueuedActionKind.Unknown;
        }
    }

    /// <summary>
    /// 检查是否正在播放攻击动画
    /// </summary>
    public static bool IsAttackPlaying
    {
        get
        {
            lock (_lock)
            {
                return _currentAnimation == AnimationType.Attack;
            }
        }
    }

    /// <summary>
    /// 检查是否正在播放 Skill 动画
    /// </summary>
    public static bool IsSkillPlaying
    {
        get
        {
            lock (_lock)
            {
                return _currentAnimation == AnimationType.Skill;
            }
        }
    }

    /// <summary>
    /// 等待当前动画播放完毕（如果有）。
    /// </summary>
    public static async Task WaitForCurrentAnimationAsync()
    {
        Task? waitTask;
        lock (_lock)
        {
            if (_currentAnimation == AnimationType.None || _animationCompletion == null)
            {
                return;
            }
            waitTask = _animationCompletion.Task;
        }

        if (waitTask != null)
        {
            try
            {
                await waitTask;
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[ChizuruAnimationCoordinator] WaitForCurrentAnimation error: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 开始攻击动画。如果当前正在播放 Skill，会等待 Skill 结束。
    /// 带有 8 秒超时保护。
    /// </summary>
    public static async Task BeginAttackAsync()
    {
        const int timeoutMs = 8000;
        var startTime = DateTime.Now;

        while (true)
        {
            Task? waitTask = null;
            lock (_lock)
            {
                if (_currentAnimation == AnimationType.None)
                {
                    _currentAnimation = AnimationType.Attack;
                    cznlib.Runtime.CznBenchmarkRuntime.MarkCombatAction();
                    _animationCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                    // 取消待执行的收尾（新动画开始，不需要收尾了）
                    CancelPendingFinishing();

                    return;
                }
                waitTask = _animationCompletion?.Task;
            }

            var elapsed = (DateTime.Now - startTime).TotalMilliseconds;
            if (elapsed > timeoutMs)
            {
                GD.PrintErr($"[ChizuruAnimationCoordinator] BeginAttackAsync timeout ({timeoutMs}ms), forcing release");
                ForceEndAnimation();
                continue;
            }

            if (waitTask != null)
            {
                try
                {
                    await waitTask.WaitAsync(TimeSpan.FromMilliseconds(1000));
                }
                catch (TimeoutException)
                {
                }
            }
            else
            {
                await Task.Delay(1);
            }
        }
    }

    /// <summary>
    /// 开始 Skill 动画。如果当前正在播放攻击，会等待攻击结束。
    /// 带有 8 秒超时保护。
    /// 
    /// 衔接优化：获取锁后检查 PreviousAnimationType == Attack，
    /// 如果是则设置 skipReadyPhase 标志。
    /// </summary>
    public static async Task BeginSkillAsync()
    {
        const int timeoutMs = 8000;
        var startTime = DateTime.Now;

        while (true)
        {
            Task? waitTask = null;
            lock (_lock)
            {
                if (_currentAnimation == AnimationType.None)
                {
                    _currentAnimation = AnimationType.Skill;
                    cznlib.Runtime.CznBenchmarkRuntime.MarkCombatAction();
                    _animationCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                    // 衔接优化：攻击→Skill，设置 skipReadyPhase
                    if (_previousAnimationType == AnimationType.Attack)
                    {
                        _skipReadyPhase = true;
                    }

                    // 取消待执行的收尾（新动画开始，不需要收尾了）
                    CancelPendingFinishing();

                    return;
                }
                waitTask = _animationCompletion?.Task;
            }

            var elapsed = (DateTime.Now - startTime).TotalMilliseconds;
            if (elapsed > timeoutMs)
            {
                GD.PrintErr($"[ChizuruAnimationCoordinator] BeginSkillAsync timeout ({timeoutMs}ms), forcing release");
                ForceEndAnimation();
                continue;
            }

            if (waitTask != null)
            {
                try
                {
                    await waitTask.WaitAsync(TimeSpan.FromMilliseconds(1000));
                }
                catch (TimeoutException)
                {
                }
            }
            else
            {
                await Task.Delay(1);
            }
        }
    }

    /// <summary>
    /// 标记攻击动画已结束，并设置收尾类型。
    /// 释放锁后自动检查队列并执行收尾。
    /// </summary>
    public static void EndAttack(FinishingType finishingType = FinishingType.Attack, NCreature? casterNode = null)
    {
        TaskCompletionSource? completionToRelease = null;
        lock (_lock)
        {
            if (_currentAnimation == AnimationType.Attack)
            {
                _currentAnimation = AnimationType.None;
                _previousAnimationType = AnimationType.Attack;
                completionToRelease = _animationCompletion;
                _animationCompletion = null;
            }
        }
        completionToRelease?.TrySetResult();

        // 设置收尾类型并启动异步收尾
        if (finishingType != FinishingType.None && casterNode != null)
        {
            _pendingFinishingType = finishingType;
            _finishingCasterNodeRef = GodotObject.WeakRef(casterNode);
            _ = TryStartFinishingAsync();
        }
    }

    /// <summary>
    /// 标记 Skill 动画已结束，并设置收尾类型。
    /// 释放锁后自动检查队列并执行收尾。
    /// </summary>
    public static void EndSkill(FinishingType finishingType = FinishingType.OffensiveSkill, NCreature? casterNode = null)
    {
        TaskCompletionSource? completionToRelease = null;
        lock (_lock)
        {
            if (_currentAnimation == AnimationType.Skill)
            {
                _currentAnimation = AnimationType.None;
                _previousAnimationType = AnimationType.Skill;
                completionToRelease = _animationCompletion;
                _animationCompletion = null;
            }
        }
        completionToRelease?.TrySetResult();

        // 设置收尾类型并启动异步收尾
        if (finishingType != FinishingType.None && casterNode != null)
        {
            _pendingFinishingType = finishingType;
            _finishingCasterNodeRef = GodotObject.WeakRef(casterNode);
            _ = TryStartFinishingAsync();
        }
    }

    /// <summary>
    /// 强制结束当前动画（用于异常恢复）。重置所有状态。
    /// </summary>
    public static void ForceEndAnimation()
    {
        TaskCompletionSource? completionToRelease;
        lock (_lock)
        {
            _currentAnimation = AnimationType.None;
            _previousAnimationType = AnimationType.None;
            _skipReadyPhase = false;
            completionToRelease = _animationCompletion;
            _animationCompletion = null;
        }
        completionToRelease?.TrySetResult();
        CancelPendingFinishing();
    }

    /// <summary>
    /// 战斗结束时的清理工作。
    /// </summary>
    public static void OnCombatEnd()
    {
        ChizuruCameraShake.StopAllShakes();
        ChizuruAttackSequenceManager.CancelAndReset();
        ChizuruAllEnemiesSequenceManager.CancelAndReset();
        ChizuruSkillSequenceManager.CancelAndReset();
        ChizuruDefenseSequenceManager.CancelAndReset();
        ChizuruGenericAttackPatch.ResetTransientState();
        UxTimeline.UxTimelineActive = false;
        ForceEndAnimation();
        ChizuruAttackAnimator.ClearOriginalPositionCache();
    }

    // ===== 统一收尾 =====

    private static void CancelPendingFinishing()
    {
        _pendingFinishingType = FinishingType.None;
        _finishingCasterNodeRef = null;
        Finishing.Cancel();
        _finishingCancelled = true; // 标记收尾被取消，正在运行的收尾 Task 会检查此标志
    }

    private static async Task TryStartFinishingAsync()
    {
        if (_finishingInProgress) return;

        var finishingType = _pendingFinishingType;
        var casterNodeRef = _finishingCasterNodeRef;

        if (finishingType == FinishingType.None || casterNodeRef == null) return;

        // 延迟收尾策略：等待 50ms，如果期间有新的 BeginAttack/BeginSkill 则取消收尾
        _finishingCancelled = false;
        int id = Finishing.Begin();
        await Task.Delay(50);

        // A newer EndAttack/EndSkill replaces the weak reference, even for the same actor.
        bool Current() => Finishing.IsCurrent(id) && ReferenceEquals(_finishingCasterNodeRef, casterNodeRef) &&
            !_finishingCancelled && _currentAnimation == AnimationType.None &&
            casterNodeRef.GetRef().AsGodotObject() is NCreature n && GodotObject.IsInstanceValid(n) &&
            n.IsInsideTree() && !n.IsQueuedForDeletion() && n.Entity.IsAlive;
        if (!Current())
        {
            Finishing.TryFinish(id);
            return;
        }
        var casterNode = (NCreature)casterNodeRef.GetRef().AsGodotObject();
        var owner = casterNode.Entity.Player?.NetId;
        if (!await Finishing.TryBeginReturnAsync(id, 0.35f, 0.05f, Current,
                () => GetQueuedAction(owner), seconds => Task.Delay(TimeSpan.FromSeconds(seconds))))
        {
            Finishing.TryFinish(id);
            return;
        }

        // 清除待执行标记
        _pendingFinishingType = FinishingType.None;
        _finishingCasterNodeRef = null;

        _previousAnimationType = AnimationType.None;
        _finishingInProgress = true;
        _finishingCancelled = false;
        try
        {
            await PlayFinishingAsync(finishingType, casterNode);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruAnimationCoordinator] PlayFinishingAsync error: {ex.Message}");
        }
        finally
        {
            Finishing.TryFinish(id);
            _finishingInProgress = false;
            if (_pendingFinishingType != FinishingType.None)
                _ = TryStartFinishingAsync();
        }
    }

    /// <summary>
    /// 统一收尾动画。根据 FinishingType 委托给 ChizuruSkillAnimator 的对应方法。
    /// </summary>
    private static async Task PlayFinishingAsync(FinishingType finishingType, NCreature casterNode)
    {
        GD.Print($"[ChizuruAnimationCoordinator] PlayFinishingAsync: type={finishingType}");
        switch (finishingType)
        {
            case FinishingType.OffensiveSkill:
                await ChizuruSkillAnimator.PlayOffensiveSkillFinishingAsync(casterNode);
                break;
            case FinishingType.SelfBuffSkill:
                await ChizuruSkillAnimator.PlaySelfBuffSkillFinishingAsync(casterNode);
                break;
            case FinishingType.Attack:
                await ChizuruSkillAnimator.PlayAttackFinishingAsync(casterNode);
                break;
        }
    }
}
