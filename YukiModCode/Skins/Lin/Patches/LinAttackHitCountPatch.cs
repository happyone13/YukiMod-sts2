using HarmonyLib;
using lin.Vfx;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Hooks;

namespace lin.Patches;

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyAttackHitCount))]
internal static class LinAttackHitCountPatch
{
    private static void Postfix(AttackCommand attackCommand, ref decimal __result) =>
        LinSingleAttack.RecordHitCount(attackCommand, ref __result);
}
