using HarmonyLib;
using lin.Vfx;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Hooks;

namespace lin.Patches;

[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCardPlayed))]
internal static class LinSkillCardPatch
{
    private static void Postfix(CardPlay cardPlay, ref Task __result)
    {
        if (LinSkillVisual.TryCreate(cardPlay) is { } timeline)
            __result = PlayBeforeResolution(__result, timeline);
    }

    private static async Task PlayBeforeResolution(Task beforeCardPlayed, LinSkillVisual timeline)
    {
        await beforeCardPlayed;
        await timeline.PlayToActionBeat();
    }
}
