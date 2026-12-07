using HarmonyLib;
using lin.Characters;
using lin.Diagnostics;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace lin.Patches;

/// <summary>
/// Diagnostic-only animation trigger observation. It never changes the trigger
/// or the resulting state machine transition.
/// </summary>
[HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
internal static class LinAnimationTracePatch
{
    [HarmonyPrefix]
    private static void Prefix(NCreature __instance, string trigger)
    {
        try
        {
            if (__instance.Visuals is LinCreatureVisuals)
                LinSpineMonitor.OnTriggerBefore(__instance, trigger);
        }
        catch
        {
            // Diagnostics must never affect the animation path.
        }
    }

    [HarmonyPostfix]
    private static void Postfix(NCreature __instance, string trigger)
    {
        try
        {
            if (__instance.Visuals is LinCreatureVisuals)
                LinSpineMonitor.OnTriggerAfter(__instance, trigger);
        }
        catch
        {
            // Diagnostics must never affect the animation path.
        }
    }
}
