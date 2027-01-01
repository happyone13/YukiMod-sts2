using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using cznlib.CombatMotion;
using cznlib.Presentation;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace chizuruCharacter.chizuruCharacterCode.Services;

/// <summary>One animation owner per combat node. All transitions run on the Godot main thread.</summary>
public static class ChizuruAnimationCoordinator
{
    public enum AnimationType { None, Attack, Skill }
    public enum FinishingType { None, OffensiveSkill, SelfBuffSkill, Attack }

    private const CznChainCards Chain = CznChainCards.Attack | CznChainCards.Skill | CznChainCards.Power;
    private static readonly Dictionary<NCreature, Actor> Actors = new(ReferenceEqualityComparer.Instance);
    internal static IEnumerable<Actor> Active => Actors.Values;
    internal static Actor? Find(NCreature node) => Actors.GetValueOrDefault(node);
    internal static bool Live(NCreature? node) => node != null && GodotObject.IsInstanceValid(node) &&
        node.IsInsideTree() && !node.IsQueuedForDeletion() && node.Entity.IsAlive;

    internal static Actor? For(NCreature node)
    {
        if (!Live(node)) return null;
        if (Actors.TryGetValue(node, out var actor)) return actor;
        actor = new Actor(node);
        Actors.Add(node, actor);
        node.TreeExiting += actor.Detach;
        return actor;
    }

    internal sealed class Actor(NCreature node)
    {
        internal NCreature Node => node;
        internal readonly CznPresentationLock Gate = new();
        internal readonly CznAttackSession Finishing = new(Chain);
        internal ActionHandle? Current;
        internal ActionHandle? Last;
        internal AnimationType Previous;
        internal ChizuruAttackSequenceManager.AttackSequence? Attack;
        internal ChizuruAllEnemiesSequenceManager.AllEnemiesSequence? Area;
        internal ChizuruSkillSequenceManager.SkillSequence? Skill;
        internal ChizuruDefenseSequenceManager.DefenseSequence? Defense;
        internal readonly ChizuruGenericAttackPatch.AttackData Data = new();
        internal bool Attached => Find(node) == this && Live(node);

        internal void CancelSequences()
        {
            Attack?.Cancel();
            Area?.Cancel();
            Skill?.Cancel();
            Defense?.Cancel();
            Data.Reset();
        }

        internal void Reset()
        {
            Gate.Reset();
            Finishing.Cancel();
            Previous = AnimationType.None;
            var action = Current;
            Last = Current = null;
            action?.Release();
        }

        internal void Detach()
        {
            if (Find(node) != this) return;
            Actors.Remove(node);
            if (GodotObject.IsInstanceValid(node)) node.TreeExiting -= Detach;
            Reset();
            CancelSequences();
        }
    }

    internal sealed class ActionHandle(Actor actor, AnimationType type, CznActionLease lease)
    {
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task Done => _done.Task;
        internal AnimationType Type => type;
        internal bool SkipReadyPhase { get; } = type == AnimationType.Skill && actor.Previous == AnimationType.Attack;
        internal bool IsCurrent => actor.Current == this && lease.IsCurrent && actor.Attached;
        internal bool IsLatest => actor.Last == this && actor.Attached;
        internal void Release()
        {
            lease.Dispose();
            _done.TrySetResult();
        }

        internal void End(FinishingType finishing = FinishingType.None)
        {
            if (actor.Current != this) return;
            actor.Current = null;
            actor.Previous = finishing == FinishingType.None ? AnimationType.None : type;
            Release();
            if (finishing != FinishingType.None && actor.Attached)
                _ = FinishAsync(actor, finishing);
        }
    }

    internal static async Task<ActionHandle?> BeginAsync(NCreature node, AnimationType type, Func<bool>? cancelled = null)
    {
        if (cancelled?.Invoke() == true) return null;
        var actor = For(node);
        if (actor == null) return null;
        while (actor.Current is { } previous)
        {
            try { await previous.Done.WaitAsync(TimeSpan.FromSeconds(8)); }
            catch (TimeoutException)
            {
                if (actor.Current != previous)
                {
                    if (!actor.Attached) return null;
                    continue;
                }
                if (cancelled?.Invoke() == true) return null;
                GD.PrintErr("[Chizuru] Animation timed out, releasing this actor only.");
                actor.Reset();
            }
            if (!actor.Attached || cancelled?.Invoke() == true) return null;
        }
        if (cancelled?.Invoke() == true) return null;
        var lease = actor.Gate.TryAcquire(CznPresentationStage.Action);
        if (lease == null) return null;
        actor.Finishing.Cancel();
        return actor.Last = actor.Current = new ActionHandle(actor, type, lease);
    }

    private static async Task FinishAsync(Actor actor, FinishingType type)
    {
        var session = actor.Finishing;
        int id = session.Begin();
        bool Current() => session.IsCurrent(id) && actor.Attached;
        try
        {
            await Task.Delay(50);
            if (!Current()) return;
            var owner = actor.Node.Entity.Player?.NetId;
            if (!await session.TryBeginReturnAsync(id, 0.35f, 0.05f, Current,
                    () => GetQueuedAction(owner), seconds => Task.Delay(TimeSpan.FromSeconds(seconds))) || !Current()) return;
            actor.Previous = AnimationType.None;
            await ChizuruSkillAnimator.FinishAsync(actor.Node, type == FinishingType.SelfBuffSkill, Current);
        }
        catch (Exception ex) { GD.PrintErr($"[Chizuru] Finish failed: {ex.Message}"); }
        finally { session.TryFinish(id); }
    }

    internal static bool HasQueuedFollowUp(NCreature node, AnimationType type)
    {
        if (!Live(node)) return false;
        var next = GetQueuedAction(node.Entity.Player?.NetId);
        return type == AnimationType.Attack ? next == CznQueuedActionKind.LocalAttack :
            type == AnimationType.Skill && next == CznQueuedActionKind.LocalSkill;
    }

    private static CznQueuedActionKind GetQueuedAction(ulong? owner)
    {
        try
        {
            var queue = RunManager.Instance?.ActionQueueSet;
            return queue == null || queue.IsEmpty ? CznQueuedActionKind.None : CznCombatQueue.ClassifyReady(queue.GetReadyAction(), owner);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Chizuru] Queue read failed: {ex.Message}");
            return CznQueuedActionKind.Unknown;
        }
    }

    internal static bool IsPlaying(NCreature node) => Find(node)?.Current != null || UxTimeline.IsPlaying(node);

    public static void OnCombatEnd()
    {
        foreach (var actor in Actors.Values.ToArray()) actor.Detach();
        ChizuruCameraShake.StopAllShakes();
        ChizuruGenericAttackPatch.ResetTransientState();
        UxTimeline.ResetOwner();
        ChizuruAttackAnimator.ClearOriginalPositionCache();
        _legacy = null;
    }

    // Keep the original actor-less API for callers controlling the local skin.
    internal static NCreature? LocalNode => NCombatRoom.Instance?.CreatureNodes.FirstOrDefault(n =>
        n.Entity.IsPlayer && LocalContext.IsMe(n.Entity));
    private static Actor? Local => LocalNode is { } node ? Find(node) : null;
    private static ActionHandle? _legacy;
    public static bool IsAttackPlaying => Local?.Current?.Type == AnimationType.Attack;
    public static bool IsSkillPlaying => Local?.Current?.Type == AnimationType.Skill;
    public static bool IsFinishingCancelled => Local?.Finishing.CurrentId is null or 0;
    public static AnimationType PreviousAnimationType => Local?.Previous ?? AnimationType.None;
    public static Task WaitForCurrentAnimationAsync() => Local?.Current?.Done ?? Task.CompletedTask;
    public static void ForceEndAnimation() => Local?.Reset();
    public static async Task<bool> HasAnyCardInQueueAsync()
    {
        var owner = RunManager.Instance?.NetService?.NetId;
        var chain = new CznAttackSession(Chain);
        if (chain.CanChain(GetQueuedAction(owner))) return true;
        await Task.Delay(100);
        return chain.CanChain(GetQueuedAction(owner));
    }

    public static Task BeginAttackAsync() => BeginLocalAsync(AnimationType.Attack);
    public static Task BeginSkillAsync() => BeginLocalAsync(AnimationType.Skill);
    private static bool _skipReady;
    private static async Task BeginLocalAsync(AnimationType type)
    {
        if (LocalNode is not { } node || await BeginAsync(node, type) is not { } handle) return;
        _legacy = handle;
        _skipReady = handle.SkipReadyPhase;
    }
    public static bool ConsumeSkipReadyPhase()
    {
        bool skip = _skipReady && _legacy?.IsCurrent == true;
        _skipReady = false;
        return skip;
    }
    public static void EndAttack(FinishingType finishingType = FinishingType.Attack, NCreature? casterNode = null)
    {
        if (_legacy?.Type == AnimationType.Attack) _legacy.End(casterNode == null ? FinishingType.None : finishingType);
    }
    public static void EndSkill(FinishingType finishingType = FinishingType.OffensiveSkill, NCreature? casterNode = null)
    {
        if (_legacy?.Type == AnimationType.Skill) _legacy.End(casterNode == null ? FinishingType.None : finishingType);
    }
}
