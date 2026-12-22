using chizuruCharacter.chizuruCharacterCode.Services;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

/// <summary>
/// 千鹤防御 Skill 序列管理器。
/// 
/// 核心设计（参考 ChizuruSkillSequenceManager）：
/// - 短时间内打出多张 Defend 牌时，循环播放 defense_play Spine 动画
/// - defense_ready + VFX 只播放一次（序列开始时）
/// - 通过 TaskCompletionSource 实现每段防御与卡牌执行的同步
/// - 序列结束后执行 idle → 清理 VFX
/// </summary>
public static class ChizuruDefenseSequenceManager
{
    public static bool IsInSequence => _currentSequence != null;
    private static readonly object ManagerLock = new();
    private static DefenseSequence? _currentSequence;
    private const int SequenceTimeoutMs = 8000;

    public static void CancelAndReset()
    {
        DefenseSequence? seq;
        lock (ManagerLock)
        {
            seq = _currentSequence;
            _currentSequence = null;
        }
        seq?.Cancel();
    }

    public static async Task TriggerDefenseAndWaitAsync(NCreature casterNode)
    {
        var now = DateTime.Now;
        Task waitTask;

        lock (ManagerLock)
        {
            if (_currentSequence != null)
            {
                var elapsed = (now - _currentSequence.LastDefenseTime).TotalMilliseconds;
                if (elapsed < SequenceTimeoutMs && _currentSequence.TryAddHit(out var addedTask))
                {
                    waitTask = addedTask;
                }
                else
                {
                    _currentSequence.Cancel();
                    var created = new DefenseSequence(casterNode);
                    _currentSequence = created;
                    waitTask = created.GetHitTask(0);
                }
            }
            else
            {
                var created = new DefenseSequence(casterNode);
                _currentSequence = created;
                waitTask = created.GetHitTask(0);
            }
        }

        await ChizuruAttackSequenceManager.WaitWithSafetyTimeoutAsync(waitTask, "[ChizuruDefenseSequenceManager]");
    }

    /// <summary>
    /// 防御序列状态接口
    /// </summary>
    public interface IDefenseSequenceState
    {
        bool ConsumePendingHit(out int hitIndex);
        bool ConsumePendingHit();
        bool IsLastHit { get; }
        int GetCurrentHitIndex();
        bool IsCancelled { get; }
        void CompleteHit(int hitIndex);
        bool HasPendingHits { get; }
        Task<bool> WaitForNewHitAsync(CancellationToken cancellationToken = default);
        bool HasPrepared { get; }
        void MarkPrepared();
        void RequestEnd();
    }

    private class DefenseSequence : IDefenseSequenceState
    {
        private readonly NCreature _casterNode;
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

        public DateTime LastDefenseTime { get; private set; }

        public DefenseSequence(NCreature casterNode)
        {
            _casterNode = casterNode;
            LastDefenseTime = DateTime.Now;
            _hitCompletionSources.Add(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            _ = PlayDefenseSequenceAsync();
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
                LastDefenseTime = DateTime.Now;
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

        private async Task PlayDefenseSequenceAsync()
        {
            try
            {
                GD.Print($"[ChizuruDefenseSequenceManager] PlayDefenseSequenceAsync starting...");
                await ChizuruSkillAnimator.PlayDefenseSequenceAsync(_casterNode, this);
                GD.Print($"[ChizuruDefenseSequenceManager] PlayDefenseSequenceAsync completed, calling EndSequence");
                EndSequence();
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[ChizuruDefenseSequenceManager] Defense sequence error: {ex.Message}");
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
                try
                {
                    return await tcs.Task.WaitAsync(TimeSpan.FromMilliseconds(200), cancellationToken);
                }
                catch (TimeoutException)
                {
                    return false;
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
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
                    _endRequested = false;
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
                _ = PlayDefenseSequenceAsync();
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