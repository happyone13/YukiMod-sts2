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
    private static DefenseSequence? _currentSequence;
    private const int SequenceTimeoutMs = 8000;

    /// <summary>
    /// 触发防御动画并等待该段完成。
    /// 如果已有进行中的序列且在超时内，则增加一段；
    /// 否则取消旧序列，创建新序列。
    /// </summary>
    public static async Task TriggerDefenseAndWaitAsync(NCreature casterNode)
    {
        var now = DateTime.Now;

        if (_currentSequence != null)
        {
            var elapsed = (now - _currentSequence.LastDefenseTime).TotalMilliseconds;
            GD.Print($"[ChizuruDefenseSequenceManager] Existing sequence found, elapsed={elapsed:F0}ms, timeout={SequenceTimeoutMs}ms");

            if (elapsed < SequenceTimeoutMs)
            {
                var tcs = _currentSequence.AddHit();
                GD.Print($"[ChizuruDefenseSequenceManager] AddHit called, waiting for completion...");
                await tcs.Task;
                GD.Print($"[ChizuruDefenseSequenceManager] Hit completed");
                return;
            }
            else
            {
                GD.Print($"[ChizuruDefenseSequenceManager] Sequence timed out, cancelling...");
                _currentSequence.Cancel();
            }
        }

        GD.Print($"[ChizuruDefenseSequenceManager] Creating new defense sequence");
        _currentSequence = new DefenseSequence(casterNode);
        await _currentSequence.WaitForHitAsync(0);
        GD.Print($"[ChizuruDefenseSequenceManager] First hit completed");
    }

    /// <summary>
    /// 防御序列状态接口
    /// </summary>
    public interface IDefenseSequenceState
    {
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
        private int _pendingHits = 1;
        private int _totalHits = 1;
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
            _hitCompletionSources.Add(new TaskCompletionSource());
            _ = PlayDefenseSequenceAsync();
        }

        public TaskCompletionSource AddHit()
        {
            lock (_lock)
            {
                if (_isCancelled)
                {
                    GD.PrintErr($"[ChizuruDefenseSequenceManager] AddHit ignored: sequence is cancelled");
                    return new TaskCompletionSource();
                }
                LastDefenseTime = DateTime.Now;
                _pendingHits++;
                _totalHits++;
                _newHitAdded = true;
                _endRequested = false;
                _newHitSignal?.TrySetResult(true);
                _newHitSignal = null;
                var tcs = new TaskCompletionSource();
                _hitCompletionSources.Add(tcs);
                GD.Print($"[ChizuruDefenseSequenceManager] AddHit: total={_totalHits}, pending={_pendingHits}, tcsIndex={_hitCompletionSources.Count - 1}");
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
                {
                    GD.PrintErr($"[ChizuruDefenseSequenceManager] WaitForHitAsync: hitIndex={hitIndex} out of range (Count={_hitCompletionSources.Count}), returning immediately");
                    return;
                }
            }
            GD.Print($"[ChizuruDefenseSequenceManager] WaitForHitAsync({hitIndex}) starting...");
            await tcs.Task;
            GD.Print($"[ChizuruDefenseSequenceManager] WaitForHitAsync({hitIndex}) completed");
        }

        public void CompleteHit(int hitIndex)
        {
            lock (_lock)
            {
                if (hitIndex < _hitCompletionSources.Count)
                {
                    _hitCompletionSources[hitIndex].TrySetResult();
                    _completedHits = Math.Max(_completedHits, hitIndex + 1);
                    GD.Print($"[ChizuruDefenseSequenceManager] CompleteHit({hitIndex}) executed, total={_totalHits}, pending={_pendingHits}, completed={_completedHits}");
                }
                else
                {
                    GD.PrintErr($"[ChizuruDefenseSequenceManager] CompleteHit({hitIndex}) out of range (Count={_hitCompletionSources.Count}), IGNORED! total={_totalHits}, pending={_pendingHits}");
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
            lock (_lock)
            {
                GD.Print($"[ChizuruDefenseSequenceManager] EndSequence called, _pendingHits={_pendingHits}, _newHitAdded={_newHitAdded}, _isCancelled={_isCancelled}, _endRequested={_endRequested}");
                
                if (_isCancelled || _endRequested)
                {
                    if (_currentSequence == this)
                        _currentSequence = null;
                    return;
                }

                if (_pendingHits > 0 || _newHitAdded)
                {
                    GD.Print($"[ChizuruDefenseSequenceManager] EndSequence: restarting sequence with _pendingHits={_pendingHits}");
                    _newHitAdded = false;
                    _endRequested = false;
                    _ = PlayDefenseSequenceAsync();
                    return;
                }

                RequestEnd();

                if (_currentSequence == this)
                    _currentSequence = null;
                GD.Print($"[ChizuruDefenseSequenceManager] EndSequence: sequence ended, _currentSequence cleared");
            }
        }
    }
}