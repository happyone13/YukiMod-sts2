using HarmonyLib;
using lin.Audio;
using lin.Characters;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace lin.Patches;

[HarmonyPatch]
internal static class LinAudioPatch
{
    // The simpler PlayOneShot overload also forwards to this FMOD entry point.
    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayOneShot),
        new[] { typeof(string), typeof(Dictionary<string, float>), typeof(float) })]
    [HarmonyPrefix]
    private static bool SuppressReplacedSound(string path)
    {
        if (LinAttackDamagePacingPatch.ShouldSuppressNativeEnemyHitSfx(path))
            return false;

        if (path == "event:/sfx/block_gain" && LinNativeCardVfxPatch.UsesCustomBlock)
            return false;

        return LinNativeCardVfxPatch.CurrentCard == null ||
            !path.StartsWith("event:/sfx/characters/", StringComparison.Ordinal);
    }

    [HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
    [HarmonyPostfix]
    private static void PlayHurtVoice(NCreature __instance, string trigger)
    {
        if (trigger == "Hit" && __instance is { Visuals: LinCreatureVisuals, Entity.IsAlive: true })
            LinAudio.Voice(__instance, "hit_01", interrupt: false);
    }

    [HarmonyPatch(typeof(SfxCmd), nameof(SfxCmd.PlayDeath), new[] { typeof(Player) })]
    [HarmonyPrefix]
    private static bool PlayDeathVoice(Player player)
    {
        if (NCombatRoom.Instance?.GetCreatureNode(player.Creature) is not { Visuals: LinCreatureVisuals } actor)
            return true;

        LinAudio.Voice(actor, "death_01");
        return false;
    }
}
