using chizuruCharacter.chizuruCharacterCode.Services;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

/// <summary>
/// 千鹤角色 Skill 序列管理器。
/// 
/// 核心设计（参考 ChizuruAttackSequenceManager）：
/// - 短时间内打出多张 Skill 牌时，循环播放 u2_buff_play Spine 动画
/// - VFX/SFX 只播放一次（序列开始时），后续段只重复 Spine 动画
/// - 通过 TaskCompletionSource 实现每段动画与卡牌执行的同步
/// - 序列结束后执行 b_idle_to_idle → idle 返回
/// </summary>
public static class ChizuruSkillSequenceManager
{
    public static bool IsInSequence => _currentSequence != null;
    private static readonly object ManagerLock = new();
    private static SkillSequence? _currentSequence;
    private const int SequenceTimeoutMs = 8000;

    public static void CancelAndReset()
    {
        SkillSequence? seq;
        lock (ManagerLock)
        {
            seq = _currentSequence;
            _currentSequence = null;
        }
        seq?.Cancel();
    }

    /// <summary>
    /// 判断两个 TargetType 是否属于同一类时间轴（Buff 或 Offensive）。
    /// 自身/友方/玩家/Osty 使用 Buff 时间轴，其他使用 Offensive 时间轴。
    /// </summary>
    private static bool IsSameTimelineGroup(TargetType a, TargetType b)
    {
        bool isABuff = a is TargetType.Self or TargetType.AnyPlayer or TargetType.AnyAlly or TargetType.Osty;
        bool isBBuff = b is TargetType.Self or TargetType.AnyPlayer or TargetType.AnyAlly or TargetType.Osty;
        return isABuff == isBBuff;
    }

    /// <summary>
    /// 触发 Skill 动画并等待该段完成。
    /// 如果已有进行中的序列且在超时内、且目标类型属于同一时间轴组，则增加一段；
    /// 否则取消旧序列，创建新序列。
    /// 
    /// 衔接优化：SkillSequence 构造函数会在 BeginSkillAsync() 之后读取
    /// ChizuruAnimationCoordinator.ConsumeSkipReadyPhase()，确保衔接标志已正确设置。
    /// </summary>
    public static async Task TriggerSkillAndWaitAsync(
        NCreature casterNode, Creature? targetCreature, TargetType targetType,
        bool skipFinishing = false)
    {
        var now = DateTime.Now;
        Task waitTask;

        lock (ManagerLock)
        {
            if (_currentSequence != null)
            {
                var elapsed = (now - _currentSequence.LastSkillTime).TotalMilliseconds;
                var sameGroup = IsSameTimelineGroup(_currentSequence.TargetType, targetType);
                if (elapsed < SequenceTimeoutMs && sameGroup && _currentSequence.TryAddHit(out var addedTask))
                {
                    waitTask = addedTask;
                }
                else
                {
                    _currentSequence.Cancel();
                    var created = new SkillSequence(casterNode, targetCreature, targetType, skipFinishing);
                    _currentSequence = created;
                    waitTask = created.GetHitTask(0);
                }
            }
            else
            {
                var created = new SkillSequence(casterNode, targetCreature, targetType, skipFinishing);
                _currentSequence = created;
                waitTask = created.GetHitTask(0);
            }
        }

        await ChizuruAttackSequenceManager.WaitWithSafetyTimeoutAsync(waitTask, "[ChizuruSkillSequenceManager]");
    }

    /// <summary>
    /// Skill 序列状态接口
    /// </summary>
    public interface ISkillSequenceState
    {
        bool ConsumePendingHit(out int hitIndex);
        bool ConsumePendingHit();
        bool IsLastHit { get; }
        int GetCurrentHitIndex();
        bool IsCancelled { get; }
        void CompleteHit(int hitIndex);
        bool HasPendingHits { get; }
        /// <summary>
        /// 纯事件驱动等待新 hit。当 AddHit 被调用时返回 true；
        /// 当 RequestEnd() 被调用时返回 false。
        /// </summary>
        Task<bool> WaitForNewHitAsync(CancellationToken cancellationToken = default);
        /// <summary>
        /// 序列是否已完成准备阶段（idle_to_b_idle + u2_buff_ready）。
        /// 用于连续 Skill 时跳过重复的准备动画。
        /// </summary>
        bool HasPrepared { get; }
        /// <summary>
        /// 标记准备阶段已完成。
        /// </summary>
        void MarkPrepared();
        /// <summary>
        /// 请求结束序列。会唤醒 WaitForNewHitAsync 并使其返回 false。
        /// </summary>
        void RequestEnd();
        /// <summary>
        /// 目标类型（Buff 或 Offensive）
        /// </summary>
        TargetType TargetType { get; }
        /// <summary>
        /// 目标生物
        /// </summary>
        Creature? TargetCreature { get; }
        /// <summary>
        /// 是否跳过准备阶段（idle_to_b_idle + ready）。
        /// 由攻击→Skill 衔接时设置为 true，让 Skill 直接从 play 阶段开始。
        /// </summary>
        bool SkipReadyPhase { get; }
        /// <summary>
        /// 是否强制跳过收尾阶段（target VFX + b_idle_to_idle + idle）。
        /// 由 KarmaFire 等攻击+Skill组合卡设置，因为 OnPlay 期间
        /// HasNextAttackCardInQueueAsync 无法检测到下一张卡。
        /// </summary>
        bool SkipFinishing { get; }
    }

    private class SkillSequence : ISkillSequenceState
    {
        private readonly NCreature _casterNode;
        private Creature? _targetCreature;
        private readonly TargetType _targetType;
        private bool _isCancelled;
        private bool _isClosed;
        private int _pendingHits = 1;
        private int _totalHits = 1;
        private int _nextConsumeIndex = 0;
        private int _completedHits = 0;
        private bool _newHitAdded = false;
        private TaskCompletionSource<bool>? _newHitSignal;
        private readonly List<TaskCompletionSource> _hitCompletionSources = new();
        private readonly object _lock = new();
        private bool _hasPrepared = false;
        private bool _endRequested = false;
        // skipReadyPhase 在 BeginSkillAsync() 之后由 PlaySkillSequenceAsync 读取并设置
        private bool _skipReadyPhase;
        private readonly bool _skipFinishing;

        public DateTime LastSkillTime { get; private set; }
        public TargetType TargetType => _targetType;
        public Creature? TargetCreature => _targetCreature;
        public bool SkipReadyPhase => _skipReadyPhase;
        public bool SkipFinishing => _skipFinishing;

        public SkillSequence(NCreature casterNode, Creature? targetCreature, TargetType targetType, bool skipFinishing = false)
        {
            _casterNode = casterNode;
            _targetCreature = targetCreature;
            _targetType = targetType;
            _skipFinishing = skipFinishing;
            LastSkillTime = DateTime.Now;
            _hitCompletionSources.Add(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            _ = PlaySkillSequenceAsync();
        }

        public bool TryAddHit(out Task hitTask)
        {
            lock (_lock)
            {
                if (_isCancelled || _isClosed)
                {
                    hitTask = Task.CompletedTask;
                    return false;
                }
                LastSkillTime = DateTime.Now;
                _pendingHits++;
                _totalHits++;
                _newHitAdded = true;
                _endRequested = false;
                _newHitSignal?.TrySetResult(true);
                _newHitSignal = null;
                var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _hitCompletionSources.Add(tcs);
                hitTask = tcs.Task;
                return true;
            }
        }

        public Task GetHitTask(int hitIndex)
        {
            lock (_lock)
            {
                if (hitIndex >= 0 && hitIndex < _hitCompletionSources.Count)
                    return _hitCompletionSources[hitIndex].Task;
                return Task.CompletedTask;
            }
        }

        public void CompleteHit(int hitIndex)
        {
            lock (_lock)
            {
                if (hitIndex >= 0 && hitIndex < _hitCompletionSources.Count)
                {
                    _hitCompletionSources[hitIndex].TrySetResult();
                    _completedHits = Math.Max(_completedHits, hitIndex + 1);
                }
            }
        }

        private void CompleteAllPendingLocked()
        {
            for (int i = 0; i < _hitCompletionSources.Count; i++)
                _hitCompletionSources[i].TrySetResult();
            _pendingHits = 0;
            _newHitAdded = false;
            _newHitSignal?.TrySetResult(false);
            _newHitSignal = null;
        }

        public void Cancel()
        {
            lock (_lock)
            {
                _isCancelled = true;
                _isClosed = true;
                CompleteAllPendingLocked();
            }

            lock (ManagerLock)
            {
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }

        private async Task PlaySkillSequenceAsync()
        {
            try
            {
                // 先获取 Skill 锁（可能需要等待攻击动画结束）
                // BeginSkillAsync() 内部会根据 PreviousAnimationType 设置 skipReadyPhase 标志
                await ChizuruAnimationCoordinator.BeginSkillAsync();

                // 在获取锁之后读取衔接标志（此时 ConsumeSkipReadyPhase 已被正确设置）
                if (!_skipReadyPhase)
                {
                    _skipReadyPhase = ChizuruAnimationCoordinator.ConsumeSkipReadyPhase();
                }

                GD.Print($"[ChizuruSkillSequenceManager] PlaySkillSequenceAsync starting... targetType={_targetType}, skipReadyPhase={_skipReadyPhase}");

                // 根据目标类型选择时间轴
                if (_targetType is TargetType.Self or TargetType.AnyPlayer or TargetType.AnyAlly or TargetType.Osty)
                {
                    await ChizuruSkillAnimator.PlaySelfBuffSequenceAsync(_casterNode, _targetCreature, this, _skipReadyPhase);
                }
                else
                {
                    await ChizuruSkillAnimator.PlayOffensiveSkillSequenceAsync(_casterNode, _targetCreature, this, _skipReadyPhase);
                }

                GD.Print($"[ChizuruSkillSequenceManager] PlaySkillSequenceAsync completed, calling EndSequence");
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[ChizuruSkillSequenceManager] Skill sequence error: {ex.Message}");
            }
            finally
            {
                // 动画方法不再调用 EndSkill()，由这里统一释放锁 + 触发收尾
                var finishingType = _targetType is TargetType.Self or TargetType.AnyPlayer or TargetType.AnyAlly or TargetType.Osty
                    ? ChizuruAnimationCoordinator.FinishingType.SelfBuffSkill
                    : ChizuruAnimationCoordinator.FinishingType.OffensiveSkill;
                ChizuruAnimationCoordinator.EndSkill(finishingType, _casterNode);
                EndSequence();
            }
        }

        public bool ConsumePendingHit(out int hitIndex)
        {
            lock (_lock)
            {
                if (_pendingHits > 0 && _nextConsumeIndex < _hitCompletionSources.Count)
                {
                    _pendingHits--;
                    _newHitAdded = false;
                    hitIndex = _nextConsumeIndex++;
                    return true;
                }
                hitIndex = -1;
                return false;
            }
        }

        public bool ConsumePendingHit() => ConsumePendingHit(out _);

        public bool IsLastHit => _pendingHits <= 0 && !_newHitAdded;
        public int GetCurrentHitIndex() => _totalHits - _pendingHits;
        public bool IsCancelled => _isCancelled;
        public bool HasPendingHits => _pendingHits > 0;
        public bool HasPrepared => _hasPrepared;

        public void MarkPrepared()
        {
            lock (_lock) { _hasPrepared = true; }
        }

        public void RequestEnd()
        {
            lock (_lock)
            {
                _endRequested = true;
                _newHitSignal?.TrySetResult(false);
                _newHitSignal = null;
            }
        }

        public async Task<bool> WaitForNewHitAsync(CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<bool>? tcs;
            lock (_lock)
            {
                if (_isCancelled || _endRequested) return false;
                if (_pendingHits > 0 || _newHitAdded) return true;
                _newHitSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                tcs = _newHitSignal;
            }
            if (tcs != null)
            {
                const int maxRetries = 2;
                for (int retry = 0; retry <= maxRetries; retry++)
                {
                    try
                    {
                        // 事件驱动 + 短超时
                        // 连续 Skill 时 AddHit 会立即唤醒（零延迟）
                        return await tcs.Task.WaitAsync(TimeSpan.FromMilliseconds(200), cancellationToken);
                    }
                    catch (TimeoutException)
                    {
                        // 超时后检查 ActionQueue：如果队列不为空，说明还有卡牌在处理，继续等待
                        try
                        {
                            var actionQueueSet = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.ActionQueueSet;
                            if (actionQueueSet != null && !actionQueueSet.IsEmpty)
                            {
                                // 队列不为空，还有卡牌在处理，重新创建等待信号
                                lock (_lock)
                                {
                                    if (_isCancelled || _endRequested) return false;
                                    _newHitSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                                    tcs = _newHitSignal;
                                }
                                continue; // 重试
                            }
                        }
                        catch (Exception)
                        {
                            // 异常时保守处理
                        }

                        // 队列为空，没有更多卡牌
                        return false;
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                }

                // 重试次数用完，结束序列
                return false;
            }
            return true;
        }

        private void EndSequence()
        {
            bool shouldRestart = false;
            lock (_lock)
            {
                if (!_isCancelled && !_endRequested && !_isClosed && (_pendingHits > 0 || _newHitAdded))
                {
                    _newHitAdded = false;
                    shouldRestart = true;
                }
                else
                {
                    _isClosed = true;
                    _endRequested = true;
                    CompleteAllPendingLocked();
                }
            }

            if (shouldRestart)
            {
                _ = PlaySkillSequenceAsync();
                return;
            }

            lock (ManagerLock)
            {
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }
    }
}
