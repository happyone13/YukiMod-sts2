using HarmonyLib;
using lin.Vfx;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Hooks;

namespace lin.Patches;

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterAttack))]
internal static class LinUxCompletionPatch
{
    private static void Postfix(AttackCommand __2, ref Task __result)
    {
        if (LinUxAttack.Find(__2) is { } ux)
            __result = ux.Finish(__result);
    }
}
