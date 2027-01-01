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
    private static Creature? ResolveAttackTarget(NCreature actor)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return null;

        var recordedTarget = ChizuruAnimationCoordinator.Find(actor)?.Data.GetTarget();
        if (recordedTarget != null)
            return recordedTarget;

        try
        {
            if (actor.Entity is { } player)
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
            if (UxTimeline.IsPlaying(nCreature) || YukiReplayVisuals.ShouldSkip(creature))
            {
                __result = Task.CompletedTask;
                return false;
            }

            var data = ChizuruAnimationCoordinator.Find(nCreature)?.Data;
            if (data is { Custom: true } or { CustomDepth: > 0 })
            {
                __result = Task.CompletedTask;
                return false;
            }

            bool isAllEnemies = data?.All == true;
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
                Creature? targetCreature = ResolveAttackTarget(nCreature);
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
    public static bool IsInSequence => ChizuruAnimationCoordinator.Active.Any(actor => actor.Attack != null);
    private const int HitWaitSafetyTimeoutMs = 4000;
    public static bool IsCustomCardHandlingAttack
    {
        get => ChizuruGenericAttackPatch.LocalData.Custom;
        set => ChizuruGenericAttackPatch.LocalData.Custom = value;
    }

    public static void RequestEndCurrentSequence()
    {
        if (ChizuruAnimationCoordinator.LocalNode is { } node)
            ChizuruAnimationCoordinator.Find(node)?.Attack?.RequestEnd();
    }

    public static void CancelAndReset()
    {
        foreach (var actor in ChizuruAnimationCoordinator.Active.ToArray())
        {
            actor.Attack?.Cancel();
            actor.Data.Custom = false;
        }
    }

    public static async Task TriggerAttackAndWaitAsync(NCreature attackerNode, Creature? target)
    {
        var actor = ChizuruAnimationCoordinator.For(attackerNode);
        if (actor == null) return;
        Task waitTask;
        if (actor.Attack is { } current && current.TryAddHit(target, out var addedTask))
        {
            waitTask = addedTask;
        }
        else
        {
            actor.Attack?.Cancel();
            int expectedHitCount = actor.Data.TakeHits();
            var created = new AttackSequence(attackerNode, target, expectedHitCount);
            actor.Attack = created;
            waitTask = created.GetHitTask(0);
            created.Start();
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

    internal sealed class AttackSequence : IAttackSequenceState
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
        }

        internal void Start() => _ = PlayAttackSequenceAsync();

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

            if (ChizuruAnimationCoordinator.Find(_attackerNode) is { } actor && actor.Attack == this)
                actor.Attack = null;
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

            int waitMs = expectMoreFromSameAttack ? 250 : 140;
            for (int retry = 0; ; retry++)
            {
                try
                {
                    return await tcs.Task.WaitAsync(TimeSpan.FromMilliseconds(waitMs), cancellationToken);
                }
                catch (TimeoutException)
                {
                    // Keep the original signal. A hit can arrive while the timeout is resuming.
                    lock (_lock)
                    {
                        if (_isCancelled || _endRequested || _isClosed) return false;
                        if (_pendingHits > 0 || _newHitAdded) return true;
                    }
                    if (retry >= 2 || !ChizuruAnimationCoordinator.HasQueuedFollowUp(
                            _attackerNode, ChizuruAnimationCoordinator.AnimationType.Attack)) return false;
                }
                catch (OperationCanceledException) { return false; }
            }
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

            if (ChizuruAnimationCoordinator.Find(_attackerNode) is { } actor && actor.Attack == this)
                actor.Attack = null;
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
    public static bool IsInSequence => ChizuruAnimationCoordinator.Active.Any(actor => actor.Area != null);

    public static void CancelAndReset()
    {
        foreach (var actor in ChizuruAnimationCoordinator.Active.ToArray())
            actor.Area?.Cancel();
    }

    public static async Task TriggerAttackAndWaitAsync(NCreature attackerNode)
    {
        var actor = ChizuruAnimationCoordinator.For(attackerNode);
        if (actor == null) return;
        Task waitTask;
        if (actor.Area is { } current && current.TryAddHit(out var addedTask))
        {
            waitTask = addedTask;
        }
        else
        {
            actor.Area?.Cancel();
            var created = new AllEnemiesSequence(attackerNode);
            actor.Area = created;
            waitTask = created.GetHitTask(0);
            created.Start();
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

    internal sealed class AllEnemiesSequence : IAllEnemiesSequenceState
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
        }

        internal void Start() => _ = PlayAttackSequenceAsync();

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

            if (ChizuruAnimationCoordinator.Find(_attackerNode) is { } actor && actor.Area == this)
                actor.Area = null;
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

            if (ChizuruAnimationCoordinator.Find(_attackerNode) is { } actor && actor.Area == this)
                actor.Area = null;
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
    internal sealed class AttackData
    {
        internal bool All, Custom;
        internal int CustomDepth;
        internal int AreaHits = 1, Hits;
        private Creature? _target;
        private long _recorded;

        internal int TakeHits()
        {
            int count = Hits;
            Hits = 0;
            return count;
        }

        internal void SetTarget(Creature? target)
        {
            _target = target;
            _recorded = System.Environment.TickCount64;
        }

        internal Creature? GetTarget()
        {
            if (System.Environment.TickCount64 - _recorded > 5000 || _target is { IsDead: true } or { IsPlayer: true })
                _target = null;
            return _target;
        }

        internal void Reset()
        {
            All = Custom = false;
            AreaHits = 1;
            Hits = 0;
            _target = null;
        }
    }

    // Actor-less callers operate on the local player only.
    private static readonly AttackData Detached = new();
    internal static AttackData LocalData => ChizuruAnimationCoordinator.LocalNode is { } node
        ? ChizuruAnimationCoordinator.For(node)?.Data ?? Detached : Detached;
    public static bool IsAllEnemiesAttack => LocalData.All;
    public static bool IsAllEnemiesAttackActive() => LocalData.All;
    public static void SetAllEnemiesAttack(bool value) => LocalData.All = value;
    public static void RecordAllEnemiesCard() => LocalData.All = true;
    public static void ClearAllEnemiesAttack() => LocalData.All = false;
    public static void SetAllEnemiesHitCount(int hitCount) => LocalData.AreaHits = hitCount;
    public static int AllEnemiesHitCount => LocalData.AreaHits;
    public static void SetExpectedHitCount(int hitCount) => LocalData.Hits = hitCount;
    public static int GetAndClearExpectedHitCount() => LocalData.TakeHits();
    public static void SetCurrentAttackTarget(Creature target) => LocalData.SetTarget(target);
    public static Creature? GetCurrentAttackTarget() => LocalData.GetTarget();
    public static void ResetTransientState()
    {
        Detached.Reset();
        foreach (var actor in ChizuruAnimationCoordinator.Active) actor.Data.Reset();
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
