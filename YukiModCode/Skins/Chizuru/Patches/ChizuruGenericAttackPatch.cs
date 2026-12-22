using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Services;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using YukiMod.YukiModCode.Services;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

/// <summary>
/// Patch CreatureCmd.TriggerAnim：完全接管千鹤角色的攻击动画。
/// </summary>
[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.TriggerAnim))]
public static class ChizuruTriggerAnimPatch
{
    private static Creature? ResolveAttackTarget()
    {
        var room = NCombatRoom.Instance;
        if (room == null) return null;

        var recordedTarget = ChizuruGenericAttackPatch.GetCurrentAttackTarget();
        if (recordedTarget != null)
            return recordedTarget;

        try
        {
            var playerNode = room.CreatureNodes.FirstOrDefault(c => c.Entity.IsPlayer);
            var player = playerNode?.Entity;
            if (player != null)
            {
                var selectionProp = player.GetType().GetProperty("Selection");
                if (selectionProp != null)
                {
                    var selection = selectionProp.GetValue(player);
                    if (selection != null)
                    {
                        var targetProp = selection.GetType().GetProperty("TargetCreature");
                        if (targetProp != null)
                        {
                            var targetCreature = targetProp.GetValue(selection) as Creature;
                            if (targetCreature != null && !targetCreature.IsDead && !targetCreature.IsPlayer)
                                return targetCreature;
                        }
                    }
                }
            }
        }
        catch { }

        var enemyNode = room.CreatureNodes.FirstOrDefault(c => !c.Entity.IsPlayer && !c.Entity.IsDead);
        if (enemyNode != null)
            return enemyNode.Entity;

        return null;
    }

    public static bool Prefix(Creature creature, string triggerName, float waitTime, ref Task __result)
    {
        if (!creature.IsPlayer)
            return true;

        if (!ChizuruSkin.IsActiveFor(creature))
            return true;

        if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant)
            return true;

        var nCreature = NCombatRoom.Instance?.GetCreatureNode(creature);
        if (nCreature == null || nCreature.Visuals is not ChizuruCreatureVisuals)
            return true;

        if (triggerName == "Attack" || triggerName == "AttackSingle" || triggerName == "AttackTriple")
        {
            if (UxTimeline.UxTimelineActive || YukiReplayVisuals.ShouldSkip(creature))
            {
                __result = Task.CompletedTask;
                return false;
            }

            if (ChizuruAttackSequenceManager.IsCustomCardHandlingAttack)
            {
                __result = Task.CompletedTask;
                return false;
            }

            bool isAllEnemies = ChizuruGenericAttackPatch.IsAllEnemiesAttackActive();
            if (!isAllEnemies && !creature.IsDead)
            {
                ChizuruAudioService.TryPlayAttackVoice();
            }

            if (isAllEnemies)
            {
                __result = ChizuruAllEnemiesSequenceManager.TriggerAttackAndWaitAsync(nCreature);
            }
            else
            {
                Creature? targetCreature = ResolveAttackTarget();
                __result = ChizuruAttackSequenceManager.TriggerAttackAndWaitAsync(nCreature, targetCreature);
            }

            return false;
        }

        if (triggerName == "Cast")
        {
            __result = Task.CompletedTask;
            return false;
        }

        return true;
    }
}

#region 单体攻击序列管理器

/// <summary>
/// 千鹤角色单体攻击序列管理器。
/// 保证任何取消、结束、异常或超时路径都会无条件释放所有挂起的 TaskCompletionSource，
/// 杜绝多段攻击（如刀上舞）或大招衔接时的永久软锁。
/// </summary>
public static class ChizuruAttackSequenceManager
{
    public static bool IsInSequence => _currentSequence != null;
    private static readonly object ManagerLock = new();
    private static AttackSequence? _currentSequence;
    private const int HitWaitSafetyTimeoutMs = 4000;

    public static bool IsCustomCardHandlingAttack { get; set; }

    public static void RequestEndCurrentSequence()
    {
        AttackSequence? seq;
        lock (ManagerLock)
        {
            seq = _currentSequence;
        }
        seq?.RequestEnd();
    }

    public static void CancelAndReset()
    {
        AttackSequence? seq;
        lock (ManagerLock)
        {
            seq = _currentSequence;
            _currentSequence = null;
        }
        seq?.Cancel();
        IsCustomCardHandlingAttack = false;
    }

    public static async Task TriggerAttackAndWaitAsync(NCreature attackerNode, Creature? target)
    {
        Task waitTask;
        lock (ManagerLock)
        {
            if (_currentSequence != null && _currentSequence.TryAddHit(target, out var addedTask))
            {
                waitTask = addedTask;
            }
            else
            {
                _currentSequence?.Cancel();
                int expectedHitCount = ChizuruGenericAttackPatch.GetAndClearExpectedHitCount();
                var created = new AttackSequence(attackerNode, target, expectedHitCount);
                _currentSequence = created;
                waitTask = created.GetHitTask(0);
            }
        }

        await WaitWithSafetyTimeoutAsync(waitTask, "[ChizuruAttackSequenceManager]");
    }

    internal static async Task WaitWithSafetyTimeoutAsync(Task waitTask, string logPrefix)
    {
        try
        {
            await waitTask.WaitAsync(TimeSpan.FromMilliseconds(HitWaitSafetyTimeoutMs));
        }
        catch (TimeoutException)
        {
            GD.PrintErr($"{logPrefix} Hit wait exceeded safety timeout ({HitWaitSafetyTimeoutMs}ms), releasing caller to prevent softlock.");
        }
        catch (OperationCanceledException)
        {
            // Never propagate cancellation back into STS2 AttackCommand.Execute.
        }
        catch (Exception ex)
        {
            GD.PrintErr($"{logPrefix} Hit wait error: {ex.Message}");
        }
    }

    public interface IAttackSequenceState
    {
        bool ConsumePendingHit(out int hitIndex);
        bool ConsumePendingHit();
        bool IsLastHit { get; }
        int GetCurrentHitIndex();
        int ExpectedHitCount { get; }
        int TotalHitsSoFar { get; }
        Creature? CurrentTarget { get; }
        bool IsCancelled { get; }
        void CompleteHit(int hitIndex);
        bool HasPendingHits { get; }
        Task<bool> WaitForNewHitAsync(CancellationToken cancellationToken = default);
        bool HasPrepared { get; }
        void MarkPrepared();
        void RequestEnd();
    }

    private sealed class AttackSequence : IAttackSequenceState
    {
        private readonly NCreature _attackerNode;
        private Creature? _target;
        private bool _isCancelled;
        private bool _isClosed;
        private int _pendingHits = 1;
        private int _totalHits = 1;
        private int _nextConsumeIndex = 0;
        private bool _newHitAdded = false;
        private TaskCompletionSource<bool>? _newHitSignal;
        private readonly List<TaskCompletionSource> _hitCompletionSources = new();
        private readonly object _lock = new();
        private bool _hasPrepared = false;
        private bool _endRequested = false;
        private readonly int _expectedHitCount;

        public AttackSequence(NCreature attackerNode, Creature? target, int expectedHitCount)
        {
            _attackerNode = attackerNode;
            _target = target;
            _expectedHitCount = expectedHitCount > 0 ? expectedHitCount : 1;
            _hitCompletionSources.Add(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            _ = PlayAttackSequenceAsync();
        }

        public bool TryAddHit(Creature? target, out Task hitTask)
        {
            lock (_lock)
            {
                if (_isCancelled || _isClosed)
                {
                    hitTask = Task.CompletedTask;
                    return false;
                }

                if (target != null) _target = target;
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
                }
            }
        }

        private void CompleteAllPendingLocked()
        {
            for (int i = 0; i < _hitCompletionSources.Count; i++)
            {
                _hitCompletionSources[i].TrySetResult();
            }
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
                // Resolve with TrySetResult (NOT TrySetCanceled) so STS2 card execution never aborts mid-action.
                CompleteAllPendingLocked();
            }

            lock (ManagerLock)
            {
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }

        private async Task PlayAttackSequenceAsync()
        {
            try
            {
                await ChizuruAttackAnimator.PlayMultiHitSequenceAsync(_attackerNode, _target, this);
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[chizuruCharacter] Attack sequence error: {ex.Message}");
            }
            finally
            {
                EndSequence();
            }
        }

        public bool ConsumePendingHit(out int hitIndex)
        {
            lock (_lock)
            {
                if (_pendingHits > 0 && _nextConsumeIndex < _hitCompletionSources.Count)
                {
                    hitIndex = _nextConsumeIndex++;
                    _pendingHits--;
                    _newHitAdded = false;
                    return true;
                }
                if (_newHitAdded)
                    _newHitAdded = false;
                hitIndex = _nextConsumeIndex;
                return false;
            }
        }

        public bool ConsumePendingHit() => ConsumePendingHit(out _);

        public bool IsLastHit
        {
            get { lock (_lock) { return _pendingHits <= 0 && !_newHitAdded; } }
        }

        public int GetCurrentHitIndex()
        {
            lock (_lock) { return _nextConsumeIndex; }
        }

        public int ExpectedHitCount => _expectedHitCount;
        public int TotalHitsSoFar { get { lock (_lock) { return _totalHits; } } }
        public Creature? CurrentTarget { get { lock (_lock) { return _target; } } }
        public bool IsCancelled { get { lock (_lock) { return _isCancelled; } } }
        public bool HasPendingHits { get { lock (_lock) { return _pendingHits > 0; } } }
        public bool HasPrepared { get { lock (_lock) { return _hasPrepared; } } }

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
            bool expectMoreFromSameAttack;
            lock (_lock)
            {
                if (_isCancelled || _endRequested || _isClosed) return false;
                if (_pendingHits > 0 || _newHitAdded) return true;

                expectMoreFromSameAttack = _totalHits < _expectedHitCount;
                // Only fast-exit on dead target when we are NOT in the middle of a multi-hit AttackCommand.
                if (!expectMoreFromSameAttack && _target != null && _target.IsDead)
                    return false;

                _newHitSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                tcs = _newHitSignal;
            }

            const int maxRetries = 2;
            int waitMs = expectMoreFromSameAttack ? 250 : 140;
            for (int retry = 0; retry <= maxRetries; retry++)
            {
                try
                {
                    return await tcs.Task.WaitAsync(TimeSpan.FromMilliseconds(waitMs), cancellationToken);
                }
                catch (TimeoutException)
                {
                    try
                    {
                        var actionQueueSet = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.ActionQueueSet;
                        if (actionQueueSet != null && !actionQueueSet.IsEmpty)
                        {
                            lock (_lock)
                            {
                                if (_isCancelled || _endRequested || _isClosed) return false;
                                if (_pendingHits > 0 || _newHitAdded) return true;
                                _newHitSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                                tcs = _newHitSignal;
                            }
                            continue;
                        }
                    }
                    catch { }

                    return false;
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }

            return false;
        }

        private int _endSequenceRetryCount = 0;
        private const int MaxEndSequenceRetries = 3;

        private void EndSequence()
        {
            bool shouldRestart = false;
            lock (_lock)
            {
                if (!_isCancelled && !_endRequested && !_isClosed &&
                    (_pendingHits > 0 || _newHitAdded) &&
                    _endSequenceRetryCount < MaxEndSequenceRetries)
                {
                    _endSequenceRetryCount++;
                    _newHitAdded = false;
                    shouldRestart = true;
                }
                else
                {
                    _isClosed = true;
                    _endRequested = true;
                    // Guarantee ZERO orphaned TCS waiters on exit!
                    CompleteAllPendingLocked();
                }
            }

            if (shouldRestart)
            {
                _ = PlayAttackSequenceAsync();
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

#endregion

#region 群体攻击序列管理器

/// <summary>
/// 千鹤角色群体攻击序列管理器。
/// </summary>
public static class ChizuruAllEnemiesSequenceManager
{
    public static bool IsInSequence => _currentSequence != null;
    private static readonly object ManagerLock = new();
    private static AllEnemiesSequence? _currentSequence;

    public static void CancelAndReset()
    {
        AllEnemiesSequence? seq;
        lock (ManagerLock)
        {
            seq = _currentSequence;
            _currentSequence = null;
        }
        seq?.Cancel();
    }

    public static async Task TriggerAttackAndWaitAsync(NCreature attackerNode)
    {
        Task waitTask;
        lock (ManagerLock)
        {
            if (_currentSequence != null && _currentSequence.TryAddHit(out var addedTask))
            {
                waitTask = addedTask;
            }
            else
            {
                _currentSequence?.Cancel();
                var created = new AllEnemiesSequence(attackerNode);
                _currentSequence = created;
                waitTask = created.GetHitTask(0);
            }
        }

        await ChizuruAttackSequenceManager.WaitWithSafetyTimeoutAsync(waitTask, "[ChizuruAllEnemiesSequenceManager]");
    }

    public interface IAllEnemiesSequenceState
    {
        bool ConsumePendingHit(out int hitIndex);
        bool ConsumePendingHit();
        bool IsLastHit { get; }
        int GetCurrentHitIndex();
        bool IsCancelled { get; }
        void CompleteHit(int hitIndex);
    }

    private sealed class AllEnemiesSequence : IAllEnemiesSequenceState
    {
        private readonly NCreature _attackerNode;
        private bool _isCancelled;
        private bool _isClosed;
        private int _pendingHits = 1;
        private int _nextConsumeIndex = 0;
        private readonly List<TaskCompletionSource> _hitCompletionSources = new();
        private readonly object _lock = new();

        public AllEnemiesSequence(NCreature attackerNode)
        {
            _attackerNode = attackerNode;
            _hitCompletionSources.Add(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            _ = PlayAttackSequenceAsync();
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
                _pendingHits++;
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
                }
            }
        }

        public void Cancel()
        {
            lock (_lock)
            {
                _isCancelled = true;
                _isClosed = true;
                _pendingHits = 0;
                for (int i = 0; i < _hitCompletionSources.Count; i++)
                    _hitCompletionSources[i].TrySetResult();
            }

            lock (ManagerLock)
            {
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }

        private async Task PlayAttackSequenceAsync()
        {
            try
            {
                await ChizuruAttackAnimator.PlayAllEnemiesSequenceAsync(_attackerNode, this);
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[chizuruCharacter] All enemies sequence error: {ex.Message}");
            }
            finally
            {
                EndSequence();
            }
        }

        public bool ConsumePendingHit(out int hitIndex)
        {
            lock (_lock)
            {
                if (_pendingHits > 0 && _nextConsumeIndex < _hitCompletionSources.Count)
                {
                    hitIndex = _nextConsumeIndex++;
                    _pendingHits--;
                    return true;
                }
                hitIndex = _nextConsumeIndex;
                return false;
            }
        }

        public bool ConsumePendingHit() => ConsumePendingHit(out _);
        public bool IsLastHit { get { lock (_lock) { return _pendingHits <= 0; } } }
        public int GetCurrentHitIndex() { lock (_lock) { return _nextConsumeIndex; } }
        public bool IsCancelled { get { lock (_lock) { return _isCancelled; } } }

        private void EndSequence()
        {
            lock (_lock)
            {
                _isCancelled = true;
                _isClosed = true;
                _pendingHits = 0;
                for (int i = 0; i < _hitCompletionSources.Count; i++)
                    _hitCompletionSources[i].TrySetResult();
            }

            lock (ManagerLock)
            {
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }
    }
}

#endregion

#region 群体攻击检测与 SetAnimationTrigger Patch

/// <summary>
/// 千鹤角色通用攻击动画 Patch。
/// 拦截 NCreature.SetAnimationTrigger("Attack")，防止原版动画播放。
/// </summary>
[HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
public static class ChizuruGenericAttackPatch
{
    public static bool IsAllEnemiesAttack => _isAllEnemiesAttack;
    private static bool _isAllEnemiesAttack;

    public static bool IsAllEnemiesAttackActive() => _isAllEnemiesAttack;

    public static void SetAllEnemiesAttack(bool value)
    {
        _isAllEnemiesAttack = value;
    }

    public static void RecordAllEnemiesCard()
    {
        _isAllEnemiesAttack = true;
    }

    public static void ClearAllEnemiesAttack()
    {
        _isAllEnemiesAttack = false;
    }

    public static void SetAllEnemiesHitCount(int hitCount)
    {
        _allEnemiesHitCount = hitCount;
    }

    private static int _allEnemiesHitCount = 1;
    public static int AllEnemiesHitCount => _allEnemiesHitCount;

    private static int _expectedHitCount = 0;

    public static void SetExpectedHitCount(int hitCount)
    {
        _expectedHitCount = hitCount;
    }

    public static int GetAndClearExpectedHitCount()
    {
        var count = _expectedHitCount;
        _expectedHitCount = 0;
        return count;
    }

    private static Creature? _currentAttackTarget;
    private static DateTime _currentAttackTargetSetTime = DateTime.MinValue;
    private const int AttackTargetTimeoutMs = 5000;

    public static void SetCurrentAttackTarget(Creature target)
    {
        _currentAttackTarget = target;
        _currentAttackTargetSetTime = DateTime.Now;
    }

    public static void ResetTransientState()
    {
        _isAllEnemiesAttack = false;
        _allEnemiesHitCount = 1;
        _expectedHitCount = 0;
        _currentAttackTarget = null;
        _currentAttackTargetSetTime = DateTime.MinValue;
    }

    public static Creature? GetCurrentAttackTarget()
    {
        var elapsed = (DateTime.Now - _currentAttackTargetSetTime).TotalMilliseconds;
        if (elapsed > AttackTargetTimeoutMs)
        {
            _currentAttackTarget = null;
            return null;
        }

        if (_currentAttackTarget != null && (_currentAttackTarget.IsDead || _currentAttackTarget.IsPlayer))
        {
            _currentAttackTarget = null;
            return null;
        }

        return _currentAttackTarget;
    }

    public static bool Prefix(NCreature __instance, string trigger)
    {
        if (__instance?.Visuals is not ChizuruCreatureVisuals)
            return true;

        if (trigger == "Attack" || trigger == "AttackSingle" || trigger == "AttackTriple")
        {
            if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant)
                return true;

            var visuals = __instance.Visuals;
            if (visuals == null || !visuals.HasSpineAnimation)
                return true;

            return false;
        }

        if (trigger == "Hit")
        {
            ChizuruAudioService.TryPlayHitVoice();
            return true;
        }

        return true;
    }
}

#endregion
