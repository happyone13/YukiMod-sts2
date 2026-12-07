using Godot;
using lin.Audio;
using lin.Characters;
using lin.Diagnostics;
using lin.Settings;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using STS2RitsuLib;

namespace lin.Vfx;

internal sealed class LinU1Attack(AttackCommand command, NCombatRoom room, NCreature actor, LinCreatureVisuals visuals)
{
    internal const string ReadyTrigger = "LinU1Ready";
    internal const string PlayTrigger = "LinU1Play";
    internal const string EndTrigger = "LinU1End";
    internal const string ReadyClip = "u1_attack_ready";
    internal const string PlayClip = "u1_attack_play";
    internal const string EndClip = "u1_attack_end";
    private const string Root = $"{Entry.ResPath}/scenes/vfx/czn_1018/u1_attack";
    private const float NominalBeatSeconds = 0.1f;
    private const float PlayEndMarginSeconds = 0.1f;
    internal bool ReplacesHitVfx { get; } = ResourceLoader.Exists($"{Root}/yisol_job_attack_play_target.tscn");
    private readonly AttackCommand _command = command;
    private readonly int _hitsPerPlay = LinVisualSettings.ReadU1BeatsPerPlay();
    private bool _begun;
    private float _beatSpacing;
    private float _lastBeatTrackTime;
    private Task _playWindow = Task.CompletedTask;

    internal static void OnAttackStarting(AttackStartingEvent evt)
    {
        var attack = evt.Attack;
        if (!attack.IsMultiTargeted || attack.IsRandomlyTargeted || attack._hitCount > 1 ||
            attack.ModelSource is not CardModel { Type: CardType.Attack } card ||
            attack.Attacker is not { } attacker || !ReferenceEquals(attacker, card.Owner.Creature) ||
            attack.TargetSide == attacker.Side || !LinSingleAttack.CanReplaceAnimation(attack, attacker) ||
            SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(attacker) is not { Visuals: LinCreatureVisuals visuals, HasSpineAnimation: true } actor)
        {
            return;
        }

        var timeline = new LinU1Attack(attack, room, actor, visuals);
        LinPerformanceDiagnostics.MarkOperation("attack.u1.bind");
        LinTrace.Info("attack.u1.bind",
            $"{LinTrace.CommandId(attack)} {LinTrace.Card(card)} hits={attack._hitCount}");
        LinAudio.SuppressNativeAttackSounds(attack);
        var afterAnimation = attack._afterAttackerAnim;
        attack.WithNoAttackerAnim().AfterAttackerAnim(async () =>
        {
            await timeline.RunVisual(timeline.Begin);
            if (afterAnimation != null)
                await afterAnimation();
        });
        if (timeline.ReplacesHitVfx)
            attack.WithHitFx();
    }

    internal static void OnAttackEnded(AttackEndedEvent evt)
    {
        if (FindActive(evt.Attack) is { } active)
            TaskHelper.RunSafely(active.RunVisual(active.End));
    }

    internal static LinU1Attack? FindActive(AttackCommand command) =>
        NCombatRoom.Instance?.GetCreatureNode(command.Attacker)?.Visuals
            is LinCreatureVisuals { U1Attack: { } active } && ReferenceEquals(active._command, command)
            ? active
            : null;

    internal async Task<bool> WaitForDamageBeat(int hitIndex, decimal totalHits)
    {
        await RunVisual(() => BeforeHit(hitIndex, totalHits));
        int hitsSoFar = hitIndex + 1;
        LinTrace.Info("attack.u1.beat",
            $"{LinTrace.CommandId(_command)} hit={hitIndex + 1} total={totalHits}");
        return hitsSoFar < totalHits && hitsSoFar % _hitsPerPlay != 0 && IsCurrent();
    }

    private async Task Begin()
    {
        if (_begun)
            return;

        _begun = true;
        LinTrace.Info("attack.u1.begin", LinTrace.CommandId(_command));
        var previous = visuals.U1Attack;
        if (previous != null)
            await previous._playWindow;
        if (!HasActor())
            return;

        visuals.RestoreAttackPosition(recover: false);
        _home = visuals.Position;
        visuals.U1Attack = this;
        LinSingleAttack.ResetVisualAppearance(visuals);

        actor.SetAnimationTrigger(LinSingleAttack.ReadyTrigger);
        await Cmd.Wait(0.2f);
        if (!IsCurrent())
            return;

        actor.SetAnimationTrigger(ReadyTrigger);
        LinAudio.Effect(actor, "se_yisol_strong_attack_ready");
        LinAudio.Voice(actor, "skill_u1_01");
        Spawn("yisol_job_attack_ready", visuals, visuals.GlobalPosition, 1.05f, 0.6f);
        Spawn("yisol_unique_strong_attack_ready_bot_glow", room.BackCombatVfxContainer,
            actor.GetBottomOfHitbox(), 1.05f, 0.6f);
        // Use the actor's ready window; the CFX continue independently.
        await Cmd.Wait(0.4667f);
    }

    private async Task BeforeHit(int hitIndex, decimal totalHits)
    {
        if (!IsCurrent())
            return;

        int beat = hitIndex % _hitsPerPlay;
        if (beat == 0)
        {
            await _playWindow;
            if (!IsCurrent())
                return;
            int groupSize = (int)Math.Clamp(decimal.Ceiling(totalHits - hitIndex), 1, _hitsPerPlay);
            await Play(groupSize);
        }
        else
        {
            await WaitForPlay(beat * _beatSpacing);
        }

        if (IsCurrent())
        {
            using var track = actor.SpineAnimation.GetCurrentTrack();
            _lastBeatTrackTime = track?.GetTrackTime() ?? 0f;
        }
    }

    private async Task Play(int groupSize)
    {
        var dash = DashToNearestEnemy();
        actor.SetAnimationTrigger(PlayTrigger);
        LinTrace.Info("attack.u1.play",
            $"{LinTrace.CommandId(_command)} group={groupSize} hits_per_play={_hitsPerPlay}");
        LinAudio.Effect(actor, "se_yisol_strong_attack_play", channel: "LinSlashSound");
        using (var track = actor.SpineAnimation.GetCurrentTrack())
        {
            var window = Math.Max(0f, (track?.GetAnimationEnd() ?? 0f) - PlayEndMarginSeconds);
            _beatSpacing = groupSize > 1 ? Math.Min(NominalBeatSeconds, window / (groupSize - 1)) : 0f;
        }
        _playWindow = WaitForPlay();
        Spawn("yisol_job_attack_play", visuals, visuals.GlobalPosition, 1.0f, 0.6f);
        foreach (var target in actor.Entity.CombatState!.GetOpponentsOf(actor.Entity))
        {
            if (!target.IsAlive || room.GetCreatureNode(target) is not { } node)
                continue;

            Spawn("yisol_strong_attack_target_bot_glow", room.BackCombatVfxContainer,
                node.GetBottomOfHitbox(), 1.2f, 0.6f);
            Spawn("yisol_job_attack_play_target", room.CombatVfxContainer, node.VfxSpawnPosition, 0.9f, 0.5f);
        }
        await dash;
    }

    private static readonly Vector2 DashOffset = new(-156f, 35f);
    private const float DashSeconds = 0.2f;
    private Vector2 _home;

    private async Task DashToNearestEnemy()
    {
        NCreature? nearest = null;
        float best = float.MaxValue;
        foreach (var candidate in room.CreatureNodes)
        {
            if (!candidate.Entity.IsAlive || candidate.Entity.Side == actor.Entity.Side || candidate.Visuals == null)
                continue;
            float distance = candidate.Visuals.GlobalPosition.DistanceTo(visuals.GlobalPosition);
            if (distance >= best)
                continue;
            best = distance;
            nearest = candidate;
        }
        if (nearest == null)
            return;

        var landing = nearest.Visuals.GlobalPosition + DashOffset;
        await visuals.CloseCombatMotion.Move(room, actor, this, () => IsCurrent(), landing, DashSeconds);
    }

    private async Task ReturnHome()
    {
        if (!HasActor())
            return;
        await visuals.CloseCombatMotion.Move(
            room, actor, this, () => IsCurrent(), _home, 0.15f, returning: true);
    }

    private async Task WaitForPlay(float? beat = null)
    {
        var tree = visuals.GetTree();
        double elapsed = 0;
        while (IsCurrent() && elapsed < 2)
        {
            using (var track = actor.SpineAnimation.GetCurrentTrack())
            {
                if (track == null || track.GetAnimationName() != PlayClip || track.IsComplete())
                    return;
                if (beat.HasValue)
                {
                    float time = track.GetTrackTime();
                    if (time >= beat.Value && time > _lastBeatTrackTime)
                        return;
                }
            }
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (IsCurrent() && !tree.Paused)
                elapsed += visuals.GetProcessDeltaTime();
        }
    }

    private async Task End()
    {
        try
        {
            LinTrace.Info("attack.u1.end", LinTrace.CommandId(_command));
            await _playWindow;
            if (!IsCurrent())
                return;

            if (actor.SpineAnimation.GetCurrentAnimationName() == PlayClip)
                actor.SetAnimationTrigger(EndTrigger);
            await ReturnHome();
        }
        finally
        {
            Restore(recover: true);
        }
    }

    internal void Restore(bool recover)
    {
        if (!GodotObject.IsInstanceValid(visuals) || !ReferenceEquals(visuals.U1Attack, this))
            return;

        visuals.U1Attack = null;
        visuals.CloseCombatMotion.Cancel(this);
        visuals.Position = _home;
        if (recover && HasActor() &&
            actor.SpineAnimation.GetCurrentAnimationName() is "attack_ready" or ReadyClip or PlayClip)
            actor.SetAnimationTrigger(EndTrigger);
    }

    private static void Spawn(string name, CanvasItem parent, Vector2 position, float lifetime, float scale) =>
        LinSingleAttack.Spawn(parent, $"{Root}/{name}.tscn", position, lifetime, scale: scale);

    private async Task RunVisual(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception error)
        {
            Restore(recover: true);
            LinTrace.Info("attack.u1.error",
                $"{LinTrace.CommandId(_command)} message={error.Message.Replace('"', '\'')}");
            Entry.Logger.Warn($"Lin U1 visual failed: {error.Message}");
        }
    }

    private bool HasActor() => GodotObject.IsInstanceValid(visuals) && visuals.IsInsideTree() &&
        ReferenceEquals(NCombatRoom.Instance, room) && GodotObject.IsInstanceValid(actor) && actor.Entity.IsAlive;

    private bool IsCurrent() => HasActor() && ReferenceEquals(visuals.U1Attack, this);
}
