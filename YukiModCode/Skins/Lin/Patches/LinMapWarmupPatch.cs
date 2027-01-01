using HarmonyLib;
using lin.Characters;
using lin.Vfx;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using YukiMod.YukiModCode.Mechanics.Settings;

namespace lin.Patches;

[HarmonyPatch(typeof(RunManager), nameof(RunManager.GenerateMap))]
internal static class LinMapWarmupPatch
{
    private static void Postfix(RunManager __instance, ref Task __result)
    {
        if (!cznlib.Warmup.CznWarmup.Enabled || !YukiModSharedSettings.CombatEffectsEnabled) return;
        if (NRun.Instance is { } run && __instance.State?.Players.Any(p => LinSkin.IsLinCharacter(p.Character)) == true)
            __result = LinPresentationWarmup.WaitForMap(__result, run);
    }
}
