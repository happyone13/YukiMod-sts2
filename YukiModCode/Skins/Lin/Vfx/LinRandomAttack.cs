using System.Runtime.CompilerServices;
using Godot;
using lin.Audio;
using lin.Characters;
using lin.Diagnostics;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using STS2RitsuLib;
using STS2RitsuLib.Combat.AttackHits;

namespace lin.Vfx;

internal sealed class LinRandomAttack(AttackCommand attack, NCombatRoom room, NCreature actor, LinCreatureVisuals visuals)
{
    internal const string ReadyTrigger = "LinRandomReady";
    internal const string ReadyClip = "ug_attack_1";
    private const string ReadyVfx = $"{Entry.ResPath}/scenes/vfx/czn_1018/ux_attack/02/rynn_1018_ux_attack2_1";
    private const float DashLeadSeconds = 0.10f;
    private const float RepositionSeconds = 0.13f;
    private const float FrontEffectSeconds = 1.454f;
    private static readonly Vector2 RearOffset = new(-LinSingleAttack.LandingOffset.X, LinSingleAttack.LandingOffset.Y);
    private static readonly ConditionalWeakTable<AttackCommand, LinRandomAttack> Attacks = new();

    private readonly float _pace = SaveManager.Instance.PrefsSave.FastMode == FastModeType.Fast ? 0.65f : 1f;
    private Task<bool> _swingFinished = Task.FromResult(false);
    private Vector2 _home;
    private Transform2D _bodyAtHome;
    private Creature? _landedTarget;

    internal bool ReplacesHitVfx { get; } =
        ResourceLoader.Exists($"{LinSingleAttack.CfxRoot}/yisol_attack_play_target.tscn");

    internal static void OnAttackStarting(AttackStartingEvent evt)
    {
        var attack = evt.Attack;
        if (!attack.IsRandomlyTargeted ||
            attack.ModelSource is not CardModel { Type: CardType.Attack } card ||
            attack.Attacker is not { } attacker || !ReferenceEquals(card.Owner.Creature, attacker) ||
            !LinSingleAttack.CanReplaceAnimation(attack, attacker) ||
            SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(attacker) is not { Visuals: LinCreatureVisuals visuals, HasSpineAnimation: true } actor)
        {
            return;
        }

        Attacks.Remove(attack);
        var timeline = new LinRandomAttack(attack, room, actor, visuals);
        Attacks.Add(attack, timeline);
        LinPerformanceDiagnostics.MarkOperation("attack.random.bind");
        LinTrace.Info("attack.random.bind",
            $"{LinTrace.CommandId(attack)} {LinTrace.Card(card)} hits={attack._hitCount}");
        LinAudio.SuppressNativeAttackSounds(attack);
        attack.WithNoAttackerAnim();
        if (timeline.ReplacesHitVfx)
            attack.WithHitFx();
    }

    internal static LinRandomAttack? Find(AttackCommand attack) =>
        Attacks.TryGetValue(attack, out var timeline) ? timeline : null;

    internal async Task FinishAttack(Task afterAttack)
    {
        try
        {
            await afterAttack;
            try
            {
                await ReturnAfterSwing();
            }
            catch (Exception error)
            {
                Entry.Logger.Warn($"Lin random attack return failed: {error.Message}");
            }
        }
        finally
        {
            LinTrace.Info("attack.random.end", LinTrace.CommandId(attack));
            Attacks.Remove(attack);
            RestorePosition();
        }
    }

    internal async Task PlayHit(AttackHitContext hit)
    {
        try
        {
            LinTrace.Info("attack.random.hit",
                $"{LinTrace.CommandId(attack)} hit={hit.HitIndex + 1}");
            await PlayHitVisual(hit);
        }
        catch (Exception error)
        {
            LinTrace.Info("attack.random.error",
                $"{LinTrace.CommandId(attack)} message={error.Message.Replace('"', '\'')}");
            Entry.Logger.Warn($"Lin random attack visual failed: {error.Message}");
        }
    }

    private async Task PlayHitVisual(AttackHitContext hit)
    {
        if (!HasActor() || hit.Targets.FirstOrDefault(target => target.IsAlive) is not { } target ||
            room.GetCreatureNode(target) is not { } targetNode)
        {
            return;
        }

        await _swingFinished;
        if (!HasActor() || !target.IsAlive || !GodotObject.IsInstanceValid(targetNode) || !targetNode.IsInsideTree())
            return;

        if (!ReferenceEquals(visuals.RandomAttack, this))
        {
            visuals.RestoreAttackPosition(recover: false);
            _home = visuals.Position;
            _bodyAtHome = actor.Body.Transform;
            _landedTarget = null;
            visuals.RandomAttack = this;
        }

        LinSingleAttack.ResetVisualAppearance(visuals);
        bool sameTarget = ReferenceEquals(_landedTarget, target);
        bool approachFromRear = sameTarget || visuals.GlobalPosition.X >= targetNode.Visuals.GlobalPosition.X;
        Face(approachFromRear);
        actor.SetAnimationTrigger(ReadyTrigger);
        if (hit.HitIndex == 0)
        {
            LinAudio.Effect(actor, "se_1018_ug_attack", channel: "LinUgSound");
            LinAudio.RandomVoice(actor, "skill_ug", 2);
        }
        SpawnReadyEffects(approachFromRear);
        await Cmd.Wait(DashLeadSeconds * _pace);
        if (!IsReadyToDash() || !target.IsAlive || !GodotObject.IsInstanceValid(targetNode) || !targetNode.IsInsideTree())
            return;

        if (!sameTarget)
        {
            var targetOrigin = targetNode.Visuals.GlobalPosition;
            if (visuals.GlobalPosition.X >= targetOrigin.X)
            {
                await Move(targetOrigin + LinSingleAttack.LandingOffset,
                    RepositionSeconds * _pace, mirrorX: true);
                if (!IsReadyToDash() || !target.IsAlive || !GodotObject.IsInstanceValid(targetNode) || !targetNode.IsInsideTree())
                    return;
                targetOrigin = targetNode.Visuals.GlobalPosition;
            }

            Face(left: false);
            await Move(targetOrigin + RearOffset, LinSingleAttack.DashSeconds * _pace);
            if (!IsReadyToDash())
                return;
            _landedTarget = target;
        }

        Face(left: true);
        bool second = hit.HitIndex % 2 == 1;
        actor.SetAnimationTrigger(second ? LinSingleAttack.SecondTrigger : LinSingleAttack.FirstTrigger);
        LinAudio.Slash(actor, second);
        _swingFinished = WaitForTrackEnd(second ? LinSingleAttack.SecondClip : LinSingleAttack.FirstClip);
        LinSingleAttack.SpawnSwingEffect(actor, visuals, second, mirrorX: true);
        await Cmd.Wait(LinSingleAttack.ImpactSeconds);
        if (!IsCurrent())
            return;

        foreach (var hitTarget in hit.Targets)
        {
            if (hitTarget.IsAlive && room.GetCreatureNode(hitTarget) is { } node)
                LinSingleAttack.SpawnHitEffects(room, node, second, mirrorX: true);
        }
    }

    private void Face(bool left)
    {
        actor.Body.Transform = left
            ? new Transform2D(-_bodyAtHome.X, _bodyAtHome.Y, _bodyAtHome.Origin)
            : _bodyAtHome;
    }

    private bool IsReadyToDash() => IsCurrent() && actor.SpineAnimation.GetCurrentAnimationName() == ReadyClip;

    private async Task Move(Vector2 destination, float duration, bool returning = false, bool mirrorX = false)
    {
        await visuals.CloseCombatMotion.Move(room, actor, this, () => IsCurrent(),
            destination, duration, returning, mirrorX);
    }

    private void SpawnReadyEffects(bool mirrorX)
    {
        LinSingleAttack.Spawn(visuals, $"{ReadyVfx}_b.tscn", visuals.GlobalPosition, 1.85f,
            scale: 0.5f, zIndex: -2, mirrorX: mirrorX);
        var front = LinSingleAttack.Spawn(visuals, $"{ReadyVfx}_f.tscn",
            visuals.GlobalPosition, FrontEffectSeconds + 0.5f, scale: 0.5f, zIndex: 2, mirrorX: mirrorX);
        if (front != null)
        {
            var tween = front.CreateTween();
            tween.TweenInterval(FrontEffectSeconds);
            tween.TweenCallback(Callable.From(() => front.Call("stop")));
        }
    }

    private async Task<bool> WaitForTrackEnd(string clip)
    {
        var tree = visuals.GetTree();
        double elapsed = 0;
        while (IsCurrent() && elapsed < 2)
        {
            using (var track = actor.SpineAnimation.GetCurrentTrack())
            {
                if (track == null || track.GetAnimationName() != clip)
                    return false;
                if (track.IsComplete())
                    return true;
            }
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (IsCurrent() && !tree.Paused)
                elapsed += visuals.GetProcessDeltaTime();
        }
        return false;
    }

    private async Task ReturnAfterSwing()
    {
        bool finished = await _swingFinished;
        if (!IsCurrent())
            return;

        await Move(_home, LinSingleAttack.ReturnSeconds * _pace, returning: true);
        if (!IsCurrent())
            return;

        string? clip = actor.SpineAnimation.GetCurrentAnimationName();
        if (clip == ReadyClip || (finished && clip is LinSingleAttack.FirstClip or LinSingleAttack.SecondClip))
        {
            using var track = actor.SpineAnimation.GetCurrentTrack();
            if (clip == ReadyClip || track?.IsComplete() == true)
                actor.SetAnimationTrigger(LinSingleAttack.RecoverTrigger);
        }
    }

    internal void RestorePosition()
    {
        if (!GodotObject.IsInstanceValid(visuals) || !ReferenceEquals(visuals.RandomAttack, this))
            return;

        LinTrace.Info("attack.random.restore", LinTrace.CommandId(attack));
        visuals.RandomAttack = null;
        visuals.CloseCombatMotion.Cancel(this);
        visuals.Position = _home;
        LinSingleAttack.ResetVisualAppearance(visuals);
        if (GodotObject.IsInstanceValid(actor))
            actor.Body.Transform = _bodyAtHome;
    }

    private bool HasActor() => GodotObject.IsInstanceValid(visuals) && visuals.IsInsideTree() &&
        ReferenceEquals(NCombatRoom.Instance, room) && actor.Entity.IsAlive;

    private bool IsCurrent() => HasActor() && ReferenceEquals(visuals.RandomAttack, this);
}
