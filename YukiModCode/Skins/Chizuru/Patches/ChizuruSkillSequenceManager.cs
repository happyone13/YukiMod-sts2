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
    private static SkillSequence? _currentSequence;
    private const int SequenceTimeoutMs = 8000;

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

        if (_currentSequence != null)
        {
            var elapsed = (now - _currentSequence.LastSkillTime).TotalMilliseconds;
            var sameGroup = IsSameTimelineGroup(_currentSequence.TargetType, targetType);
            GD.Print($"[ChizuruSkillSequenceManager] Existing sequence found, elapsed={elapsed:F0}ms, timeout={SequenceTimeoutMs}ms, sameGroup={sameGroup}");
            
            if (elapsed < SequenceTimeoutMs && sameGroup)
            {
                var tcs = _currentSequence.AddHit();
                GD.Print($"[ChizuruSkillSequenceManager] AddHit called, waiting for completion...");
                await tcs.Task;
                GD.Print($"[ChizuruSkillSequenceManager] Hit completed");
                return;
            }
            else
            {
                GD.Print($"[ChizuruSkillSequenceManager] Sequence timed out or different timeline group, cancelling...");
                _currentSequence.Cancel();
            }
        }

        // skipReadyPhase 由 SkillSequence 在 BeginSkillAsync() 之后从协调器读取
        _currentSequence = new SkillSequence(casterNode, targetCreature, targetType, skipFinishing);
        await _currentSequence.WaitForHitAsync(0);
        GD.Print($"[ChizuruSkillSequenceManager] First hit completed");
    }

    /// <summary>
    /// Skill 序列状态接口
    /// </summary>
    public interface ISkillSequenceState
    {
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
        private int _pendingHits = 1;
        private int _totalHits = 1;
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
            _hitCompletionSources.Add(new TaskCompletionSource());
            _ = PlaySkillSequenceAsync();
        }

        public TaskCompletionSource AddHit()
        {
            lock (_lock)
            {
                if (_isCancelled) return new TaskCompletionSource();
                LastSkillTime = DateTime.Now;
                _pendingHits++;
                _totalHits++;
                _newHitAdded = true;
                _endRequested = false;
                _newHitSignal?.TrySetResult(true);
                _newHitSignal = null;
                var tcs = new TaskCompletionSource();
                _hitCompletionSources.Add(tcs);
                return tcs;
            }
        }

        public async Task WaitForHitAsync(int hitIndex)
        {
            TaskCompletionSource? tcs;
            lock (_lock)
            {
                if (hitIndex < _hitCompletionSources.Count)
                    tcs = _hitCompletionSources[hitIndex];
                else
                    return;
            }
            await tcs.Task;
        }

        public void CompleteHit(int hitIndex)
        {
            lock (_lock)
            {
                if (hitIndex < _hitCompletionSources.Count)
                {
                    _hitCompletionSources[hitIndex].TrySetResult();
                    _completedHits = Math.Max(_completedHits, hitIndex + 1);
                }
            }
        }

        public void Cancel()
        {
            lock (_lock)
            {
                _isCancelled = true;
                _pendingHits = 0;
                _newHitAdded = false;
                foreach (var tcs in _hitCompletionSources)
                    tcs.TrySetCanceled();
                _newHitSignal?.TrySetResult(false);
                _newHitSignal = null;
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

        public bool ConsumePendingHit()
        {
            lock (_lock)
            {
                if (_pendingHits > 0)
                {
                    _pendingHits--;
                    _newHitAdded = false;
                    return true;
                }
                return false;
            }
        }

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
                _newHitSignal = new TaskCompletionSource<bool>();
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
                                    _newHitSignal = new TaskCompletionSource<bool>();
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
            lock (_lock)
            {
                // 如果序列已被取消或请求结束，不再重新启动，直接清理
                if (_isCancelled || _endRequested)
                {
                    if (_currentSequence == this)
                        _currentSequence = null;
                    return;
                }

                // 如果有新的 hit 加入（AddHit 在序列结束时调用），重新启动动画序列
                if (_pendingHits > 0 || _newHitAdded)
                {
                    _newHitAdded = false;
                    _ = PlaySkillSequenceAsync();
                    return;
                }

                // 没有 pending hit，请求结束序列
                RequestEnd();

                // 序列已结束，清理 _currentSequence 防止被错误复用
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }
    }
}
