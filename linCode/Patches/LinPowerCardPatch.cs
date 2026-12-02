using HarmonyLib;
using lin.Vfx;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace lin.Patches;

[HarmonyPatch]
internal static class LinPowerCardPatch
{
    [HarmonyPatch(typeof(CardModel), "PlayPowerCardFlyVfx")]
    [HarmonyPrefix]
    private static void StartU4(CardModel __instance, out Task? __state) =>
        __state = LinU4Buff.Start(__instance);

    [HarmonyPatch(typeof(CardModel), "PlayPowerCardFlyVfx")]
    [HarmonyPostfix]
    private static void WaitForU4(Task? __state, ref Task __result)
    {
        if (__state != null)
            __result = Task.WhenAll(__result, __state);
    }

    [HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
    [HarmonyPrefix]
    private static bool SkipDuplicateCast(NCreature __instance, string trigger) =>
        trigger is not ("Cast" or "PowerUp") ||
        !(LinSkillVisual.OwnsCastAnimation(__instance) || LinU4Buff.OwnsCastAnimation(__instance));

    // cure / debuff 轴沿用 arabella 的做法：卡牌自带的 TriggerAnim("Cast", 0.25s) 虽然动画已被上面拦掉，
    // 但它的等待会决定卡的数值结算时刻；对齐到该轴真实的 HIT 时刻后，结算正好落在特效动作点上。
    [HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.TriggerAnim))]
    [HarmonyPrefix]
    private static void AlignCureCastWait(Creature creature, string triggerName, ref float waitTime)
    {
        if (triggerName is not ("Cast" or "PowerUp"))
            return;
        if (NCombatRoom.Instance?.GetCreatureNode(creature) is { } node &&
            LinSkillVisual.CastWaitFor(node) is { } wait)
        {
            waitTime = wait;
        }
    }
}
