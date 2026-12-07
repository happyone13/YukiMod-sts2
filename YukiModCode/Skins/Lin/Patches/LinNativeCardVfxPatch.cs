using System.Reflection;
using Godot;
using HarmonyLib;
using lin.Characters;
using lin.Diagnostics;
using lin.Vfx;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Nodes.Vfx.Cards;
using MegaCrit.Sts2.Core.Nodes.Vfx.Ui;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using MegaCrit.Sts2.Core.ValueProps;

namespace lin.Patches;

internal static class LinNativeCardVfxPatch
{
    private static readonly AsyncLocal<CardModel?> ActiveCard = new();
    private static readonly AsyncLocal<Creature?> BlockRecipient = new();
    private const string HidePowerIcon = "lin_hide_power_mapping_icon";

    internal static CardModel? CurrentCard => ActiveCard.Value;
    internal static bool UsesCustomBlock => BlockRecipient.Value != null;

    // Async game methods capture this value when they suspend. Restore the caller's scope immediately.
    [HarmonyPatch]
    private static class CardScope
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(CardModel), nameof(CardModel.OnPlayWrapper)),
            AccessTools.Method(typeof(CardModel), "EnqueueManualPlay"),
        ];

        private static void Prefix(CardModel __instance, out CardModel? __state)
        {
            __state = ActiveCard.Value;
            ActiveCard.Value = SaveManager.Instance.PrefsSave.FastMode != FastModeType.Instant &&
                __instance.Type is CardType.Attack or CardType.Skill or CardType.Power &&
                NCombatRoom.Instance?.GetCreatureNode(__instance.Owner.Creature) is
                    { Visuals: LinCreatureVisuals, HasSpineAnimation: true, Entity.IsAlive: true }
                ? __instance
                : null;
            if (ActiveCard.Value != null)
            {
                LinTrace.Info("card.native_vfx_scope",
                    $"{LinTrace.Card(ActiveCard.Value)} scope=active");
            }
        }

        private static void Finalizer(CardModel? __state) => ActiveCard.Value = __state;
    }

    [HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.GainBlock),
        [typeof(Creature), typeof(decimal), typeof(ValueProp), typeof(CardPlay), typeof(bool)])]
    private static class BlockScope
    {
        private static void Prefix(Creature creature, CardPlay? cardPlay, out Creature? __state)
        {
            __state = BlockRecipient.Value;
            BlockRecipient.Value = cardPlay != null && ReferenceEquals(ActiveCard.Value, cardPlay.Card) &&
                LinSkillVisual.ReplacesBlockVfx(cardPlay, creature) ? creature : null;
            if (BlockRecipient.Value != null)
            {
                LinTrace.Info("vfx.native_suppressed",
                    $"{LinTrace.Card(cardPlay?.Card)} kind=block target={creature.Name}");
            }
        }

        private static void Finalizer(Creature? __state) => BlockRecipient.Value = __state;
    }

    [HarmonyPatch]
    private static class DirectCreatureVfx
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(VfxCmd), nameof(VfxCmd.PlayOnCreature)),
            AccessTools.Method(typeof(VfxCmd), nameof(VfxCmd.PlayOnCreatureCenter)),
        ];

        private static bool Prefix(Creature target, string path)
        {
            if (path == "vfx/vfx_block")
            {
                bool suppress = ReferenceEquals(target, BlockRecipient.Value);
                if (suppress)
                    LinTrace.Info("vfx.native_suppressed",
                        $"path={path} target={target.Name}");
                return !suppress;
            }

            bool suppressAttack = ActiveCard.Value is { } card &&
                ReferenceEquals(card.Owner.Creature, target) &&
                path is ("vfx/vfx_bloody_impact" or "vfx/vfx_blood_wall" or "vfx/vfx_gaze");
            if (suppressAttack)
                LinTrace.Info("vfx.native_suppressed",
                    $"{LinTrace.Card(ActiveCard.Value)} path={path} target={target.Name}");
            return !suppressAttack;
        }
    }

    [HarmonyPatch]
    private static class AttackFactories
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(NFireBurstVfx), nameof(NFireBurstVfx.Create), [typeof(Creature), typeof(float)]),
            AccessTools.Method(typeof(NBigSlashVfx), nameof(NBigSlashVfx.Create), [typeof(Creature)]),
            AccessTools.Method(typeof(NBigSlashImpactVfx), nameof(NBigSlashImpactVfx.Create), [typeof(Creature)]),
            AccessTools.Method(typeof(NSpikeSplashVfx), nameof(NSpikeSplashVfx.Create)),
            AccessTools.Method(typeof(NHorizontalLinesVfx), nameof(NHorizontalLinesVfx.Create)),
            AccessTools.Method(typeof(NSmokyVignetteVfx), nameof(NSmokyVignetteVfx.Create)),
        ];

        private static bool Prefix() => ActiveCard.Value?.Type != CardType.Attack;
    }

    [HarmonyPatch(typeof(NGroundFireVfx), nameof(NGroundFireVfx.Create))]
    private static class GroundFire
    {
        private static bool Prefix(Creature target) =>
            ActiveCard.Value is not { } card ||
            (card.Type != CardType.Attack && !ReferenceEquals(card.Owner.Creature, target));
    }

    [HarmonyPatch]
    private static class CastFactories
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(NPowerUpVfx), nameof(NPowerUpVfx.CreateNormal)),
            AccessTools.Method(typeof(NFireBurningVfx), nameof(NFireBurningVfx.Create),
                [typeof(Creature), typeof(float), typeof(bool)]),
            AccessTools.Method(typeof(NHellraiserVfx), nameof(NHellraiserVfx.Create)),
        ];

        private static bool Prefix(Creature __0) =>
            ActiveCard.Value is not { Type: CardType.Skill or CardType.Power } card ||
            !ReferenceEquals(card.Owner.Creature, __0);
    }

    [ThreadStatic] private static bool _hidePowerMapping;

    [HarmonyPatch(typeof(NCreature), "OnPowerIncreased")]
    private static class PowerMappingScope
    {
        private static void Prefix(PowerModel power, out bool __state)
        {
            __state = _hidePowerMapping;
            _hidePowerMapping = ActiveCard.Value is { Type: CardType.Skill or CardType.Power } card &&
                ReferenceEquals(card.Owner.Creature, power.Applier);
        }

        private static void Finalizer(bool __state) => _hidePowerMapping = __state;
    }

    [HarmonyPatch(typeof(NPowerAppliedVfx), nameof(NPowerAppliedVfx.Create))]
    private static class PowerMappingTag
    {
        private static void Postfix(NPowerAppliedVfx? __result)
        {
            if (_hidePowerMapping)
                __result?.SetMeta(HidePowerIcon, true);
        }
    }

    [HarmonyPatch(typeof(NPowerAppliedVfx), nameof(NPowerAppliedVfx._Ready))]
    private static class PowerMappingText
    {
        private static void Postfix(NPowerAppliedVfx __instance)
        {
            if (__instance.HasMeta(HidePowerIcon) && __instance.GetNodeOrNull<Control>("Icon") is { } icon)
                icon.Hide();
        }
    }

    [HarmonyPatch]
    private static class PowerMappingBursts
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(NPowerAppliedBuffVfx), nameof(NPowerAppliedBuffVfx.Create)),
            AccessTools.Method(typeof(NPowerAppliedDebuffVfx), nameof(NPowerAppliedDebuffVfx.Create)),
        ];

        private static bool Prefix() => !_hidePowerMapping;
    }
}
