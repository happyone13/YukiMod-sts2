using HarmonyLib;
using lin.Characters;
using lin.Diagnostics;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace lin.Patches;

/// <summary>
/// Records actual card-play entry for Lin-owned combat visuals.
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.OnPlayWrapper))]
internal static class LinCardPlayLogPatch
{
    [HarmonyPrefix]
    private static void Prefix(CardModel __instance, Creature? target, bool isAutoPlay)
    {
        if (!LinTrace.IsCardPlayDiagnosticsEnabled &&
            !LinTrace.IsPerformanceDiagnosticsEnabled)
            return;

        try
        {
            if (__instance.Owner?.Creature is not { } owner ||
                NCombatRoom.Instance?.GetCreatureNode(owner)?.Visuals is not LinCreatureVisuals)
                return;

            LinPerformanceDiagnostics.MarkCard(__instance.Id.ToString());
            if (!LinTrace.IsCardPlayDiagnosticsEnabled)
                return;

            LinTrace.CardPlayInfo("card.play.begin",
                $"{LinTrace.Card(__instance)} target={target?.Name ?? "none"} " +
                $"auto={isAutoPlay} {LinTrace.Creature(owner)} " +
                $"timeline={LinTrace.Timeline(owner)}");
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin card-play log failed: {error.Message}");
        }
    }
}
