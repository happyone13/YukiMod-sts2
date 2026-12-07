using System;
using chizuruCharacter.chizuruCharacterCode.Vfx;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

[HarmonyPatch]
internal static class ChizuruBattleReadySelectionPatch
{
    [HarmonyPatch(typeof(NPlayerHand), nameof(NPlayerHand.StartCardPlay))]
    [HarmonyPostfix]
    private static void AfterStartCardPlay(NPlayerHand __instance)
    {
        if (__instance._currentCardPlay is not { } selection)
            return;

        try
        {
            ChizuruBattleReady.NotifySelected(selection);
        }
        catch (Exception ex)
        {
            ChizuruMainFile.Logger.Warn($"[ChizuruBattleReady] StartCardPlay failed: {ex.Message}");
        }
    }

    [HarmonyPatch(typeof(NHandCardHolder), "DoCardHoverEffects")]
    [HarmonyPostfix]
    private static void AfterHandHoverEffects(NHandCardHolder __instance, bool isHovered)
    {
        try
        {
            CardModel? card = __instance.CardModel;
            if (card == null)
                return;

            if (isHovered)
            {
                ChizuruBattleReady.NotifyHovered(card, hovered: true);
                return;
            }

            if (__instance.HasFocus() || Input.IsMouseButtonPressed(MouseButton.Left))
                return;

            ChizuruBattleReady.NotifyHovered(card, hovered: false);
        }
        catch (Exception ex)
        {
            ChizuruMainFile.Logger.Warn($"[ChizuruBattleReady] Hover failed: {ex.Message}");
        }
    }

    [HarmonyPatch(typeof(NHandCardHolder), "OnFocus")]
    [HarmonyPostfix]
    private static void AfterHandFocus(NHandCardHolder __instance)
    {
        try
        {
            ChizuruBattleReady.NotifyUiFocused(__instance.CardModel, focused: true);
        }
        catch { }
    }

    [HarmonyPatch(typeof(NHandCardHolder), "OnUnfocus")]
    [HarmonyPostfix]
    private static void AfterHandUnfocus(NHandCardHolder __instance)
    {
        try
        {
            ChizuruBattleReady.NotifyUiFocused(__instance.CardModel, focused: false);
        }
        catch { }
    }
}
