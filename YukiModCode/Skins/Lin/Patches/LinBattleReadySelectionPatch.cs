using HarmonyLib;
using lin.Vfx;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace lin.Patches;

[HarmonyPatch(typeof(NPlayerHand), nameof(NPlayerHand.StartCardPlay))]
internal static class LinBattleReadySelectionPatch
{
    private static void Postfix(NPlayerHand __instance)
    {
        if (__instance._currentCardPlay is not { } selection)
            return;

        try
        {
            LinBattleReady.NotifySelected(selection);
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin battle-ready selection failed: {error.Message}");
        }
    }
}
