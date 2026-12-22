using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Services;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

/// <summary>
/// Patch AttackCommand.FromCard：检测 AllEnemies 卡牌并记录（仅千鹤皮肤生效）
/// </summary>
[HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.FromCard))]
public static class AttackCommandFromCardPatch
{
    public static void Postfix(AttackCommand __result)
    {
        if (UxTimeline.UxTimelineActive)
            return;

        if (__result.ModelSource is CardModel card && card.TargetType == TargetType.AllEnemies)
        {
            var attacker = __result.Attacker;
            if (attacker != null && ChizuruSkin.IsActiveFor(attacker))
            {
                ChizuruGenericAttackPatch.RecordAllEnemiesCard();
            }
        }
    }
}

[HarmonyPatch(typeof(NCreature), "SetAnimationTrigger")]
public static class NCreatureSetAnimationTriggerPatch
{
    public static bool Prefix(NCreature __instance, string trigger)
    {
        if (trigger == "Attack" && UxTimeline.UxTimelineActive && __instance.Visuals is ChizuruCreatureVisuals)
        {
            return false;
        }
        return true;
    }
}

/// <summary>
/// Patch AttackCommand.Execute：记录 hitCount 用于群体攻击动画，记录当前攻击目标（仅千鹤皮肤生效）
/// </summary>
[HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.Execute))]
public static class AttackCommandExecutePatch
{
    public static void Prefix(AttackCommand __instance)
    {
        var attacker = __instance.Attacker;
        if (attacker == null || !ChizuruSkin.IsActiveFor(attacker))
            return;

        if (UxTimeline.UxTimelineActive)
            return;

#if STS2_115
        if (__instance.IsSingleTargeted && __instance.SingleTarget is { } target)
#else
        if (__instance.IsSingleTargeted && __instance._singleTarget is { } target)
#endif
        {
            ChizuruGenericAttackPatch.SetCurrentAttackTarget(target);
        }

        int hitCount = (int)Math.Max(0m, decimal.Ceiling(__instance._hitCount));
        if (__instance.ModelSource is CardModel card && card.TargetType == TargetType.AllEnemies)
        {
            ChizuruGenericAttackPatch.RecordAllEnemiesCard();
            ChizuruGenericAttackPatch.SetAllEnemiesHitCount(hitCount);
        }
        else
        {
            ChizuruGenericAttackPatch.ClearAllEnemiesAttack();
            ChizuruGenericAttackPatch.SetExpectedHitCount(hitCount);
        }
    }
}
