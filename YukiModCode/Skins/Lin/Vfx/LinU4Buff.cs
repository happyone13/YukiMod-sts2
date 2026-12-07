using Godot;
using lin.Audio;
using lin.Characters;
using lin.Diagnostics;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using STS2RitsuLib;

namespace lin.Vfx;

internal sealed class LinU4Buff(CardModel card, NCombatRoom room, NCreature actor, LinCreatureVisuals visuals)
{
    internal const string ReadyTrigger = "LinU4Ready";
    internal const string PlayTrigger = "LinU4Play";
    internal const string ReadyClip = "u4_buff_ready";
    internal const string PlayClip = "u4_buff_play";
    private const float ActionTime = 0.8f;
    private const string Root = $"{Entry.ResPath}/scenes/vfx/czn_1018/u4_buff";

    private bool _atActionBeat;

    internal static Task? Start(CardModel card)
    {
        if (card.Type != CardType.Power || LinSkillVisual.UsesCureAxis(card) ||
            CombatManager.Instance.IsOverOrEnding ||
            SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(card.Owner.Creature) is not
                { Visuals: LinCreatureVisuals visuals, HasSpineAnimation: true, Entity.IsAlive: true } actor)
        {
            return null;
        }

        var cast = new LinU4Buff(card, room, actor, visuals);
        visuals.U4Buff = cast;
        LinTrace.Info("buff.begin", LinTrace.Card(card));
        return cast.PlayToActionBeat();
    }

    internal static bool OwnsCastAnimation(NCreature actor) =>
        actor.Visuals is LinCreatureVisuals { U4Buff: not null } &&
        actor.SpineAnimation.GetCurrentAnimationName() is ReadyClip or PlayClip;

    internal static void OnCardPlaying(CardPlayingEvent evt)
    {
        var play = evt.CardPlay;
        var room = NCombatRoom.Instance;
        if (room?.GetCreatureNode(play.Card.Owner.Creature)?.Visuals is not LinCreatureVisuals { U4Buff: { } cast })
            return;

        if (!ReferenceEquals(play.Card, cast._card))
        {
            cast.Clear();
            return;
        }

        if (cast._atActionBeat && cast.IsCurrent() &&
            room.GetCreatureNode(play.Target ?? play.Card.Owner.Creature) is { } target)
        {
            cast._atActionBeat = false;
            LinTrace.Info("buff.action",
                $"{LinTrace.Card(play.Card)} target={target.Entity.Name}");
            LinSingleAttack.Spawn(room.CombatVfxContainer, $"{Root}/system_eff_buff.tscn",
                target.VfxSpawnPosition, 1.3f, scale: 0.6f);
        }
    }

    internal static void OnCardPlayed(CardPlayedEvent evt)
    {
        var played = evt.CardPlay.Card;
        if (NCombatRoom.Instance?.GetCreatureNode(played.Owner.Creature)?.Visuals
                is LinCreatureVisuals { U4Buff: { } cast } && ReferenceEquals(played, cast._card))
        {
            LinTrace.Info("buff.end", LinTrace.Card(played));
            cast.Clear();
        }
    }

    private readonly CardModel _card = card;

    private async Task PlayToActionBeat()
    {
        try
        {
            visuals.RestoreAttackPosition(recover: false);
            actor.SetAnimationTrigger(ReadyTrigger);
            if (!await WaitForTrack(ReadyClip))
                return;

            actor.SetAnimationTrigger(PlayTrigger);
            LinTrace.Info("buff.play", LinTrace.Card(_card));
            LinAudio.Effect(actor, "se_yisol_buff");
            LinAudio.Voice(actor, "skill_u4_01");
            LinSingleAttack.Spawn(visuals, $"{Root}/yisol_buff_play.tscn", visuals.GlobalPosition, 1.05f, scale: 0.6f);
            LinSingleAttack.Spawn(room.BackCombatVfxContainer, $"{Root}/yisol_buff_play_botglow.tscn",
                actor.GetBottomOfHitbox(), 1.05f);
            _atActionBeat = await WaitForTrack(PlayClip, ActionTime);
        }
        catch (Exception error)
        {
            LinTrace.Info("buff.error",
                $"{LinTrace.Card(_card)} message={error.Message.Replace('"', '\'')}");
            Entry.Logger.Warn($"Lin U4 visual failed: {error.Message}");
        }
        finally
        {
            if (!_atActionBeat)
                Clear();
        }
    }

    private async Task<bool> WaitForTrack(string clip, float? beat = null)
    {
        var tree = visuals.GetTree();
        double elapsed = 0;
        while (IsCurrent() && elapsed < 2)
        {
            using (var track = actor.SpineAnimation.GetCurrentTrack())
            {
                if (track == null || track.GetAnimationName() != clip)
                    return false;
                if (beat.HasValue ? track.GetTrackTime() >= beat.Value : track.IsComplete())
                    return true;
            }
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (IsCurrent() && !tree.Paused)
                elapsed += visuals.GetProcessDeltaTime();
        }
        return false;
    }

    private bool IsCurrent() => GodotObject.IsInstanceValid(visuals) && visuals.IsInsideTree() &&
        ReferenceEquals(NCombatRoom.Instance, room) && !CombatManager.Instance.IsOverOrEnding &&
        actor.Entity.IsAlive && ReferenceEquals(visuals.U4Buff, this);

    private void Clear()
    {
        if (GodotObject.IsInstanceValid(visuals) && ReferenceEquals(visuals.U4Buff, this))
            visuals.U4Buff = null;
    }
}
