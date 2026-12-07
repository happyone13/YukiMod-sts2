using HarmonyLib;
using lin.Vfx;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Hooks;

namespace lin.Patches;

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterAttack))]
internal static class LinRandomAttackReturnPatch
{
    private static void Postfix(AttackCommand command, ref Task __result)
    {
        if (LinRandomAttack.Find(command) is { } timeline)
            __result = timeline.FinishAttack(__result);
    }
}
