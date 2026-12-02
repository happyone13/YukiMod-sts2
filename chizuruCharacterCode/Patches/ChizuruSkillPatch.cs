using System.Reflection;
using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Services;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using YukiMod.YukiModCode.Services;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

/// <summary>
/// Patch SfxCmd.Play：拦截千鹤角色的 Cast SFX，避免与自定义 Skill 音效重叠。
/// 
/// 原理：千鹤角色的 CastSfx 路径包含 "chizuru" 和 "cast"，
/// 当 Skill VFX 时间轴播放时，如果原版 TriggerAnim 也播放 CastSfx，
/// 会导致两个音效重叠。此 Patch 拦截千鹤的 CastSfx，让 VFX 时间轴自行播放音效。
/// </summary>
[HarmonyPatch(typeof(SfxCmd))]
public static class ChizuruSkillSfxPatch
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        return AccessTools.GetDeclaredMethods(typeof(SfxCmd))
            .Where(m => m.Name == nameof(SfxCmd.Play));
    }

    [HarmonyPrefix]
    private static bool Prefix(MethodBase __originalMethod, object[] __args)
    {
        string? sfx = __args.OfType<string>().FirstOrDefault();
        if (string.IsNullOrWhiteSpace(sfx)) return true;

        var key = sfx.Trim().ToLowerInvariant();
        
        // 拦截千鹤角色的 Cast SFX（路径包含 chizuru 和 cast）
        if (key.Contains("chizuru") && key.Contains("cast"))
        {
            // 跳过原版 Cast SFX，由 ChizuruSkillAnimator 自行播放
            return false;
        }

        return true;
    }
}

/// <summary>
/// Patch CardModel.OnPlayWrapper：在千鹤角色打出任何 Skill 或 Power 卡牌时（包括原版卡牌），
/// 启动自定义 VFX 时间轴，并让 OnPlayWrapper 的调用者等待 VFX 完成。
/// 
/// 为什么需要这个 Patch：
/// - 不是所有 Skill/Power 卡牌都会调用 CreatureCmd.TriggerAnim("Cast")
/// - 例如 Defend 只调用 CreatureCmd.GainBlock，不触发 TriggerAnim
/// - 原版 Skill 的 OnPlay 执行很快，OnPlayWrapper 很快就把卡牌移出牌堆并继续下一张牌
/// - 如果不阻塞 OnPlayWrapper，VFX 时间轴还在播，下一张牌就开始执行了
/// 
/// 解决方案：
/// - 使用 Postfix(ref Task __result) 修改返回的 Task
/// - 让原 Task 完成后，继续等待 VFX Task 完成
/// - 这样 ActionQueue 会等待 VFX 播完才继续下一张牌
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.OnPlayWrapper))]
public static class ChizuruSkillCardVfxPatch
{
    [HarmonyPostfix]
    public static void Postfix(CardModel __instance, ref Task __result)
    {
        // 只处理 Skill 和 Power 卡牌
        if (__instance.Type != CardType.Skill && __instance.Type != CardType.Power)
            return;

        // 只处理千鹤皮肤
        var player = __instance.Owner;
        if (player == null || !ChizuruSkin.IsActiveFor(player))
            return;

        if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            YukiReplayVisuals.ShouldSkip(player.Creature))
            return;

        // 格挡技能牌使用专门的防御护盾时间轴
        if (__instance.Type == CardType.Skill && __instance.GainsBlock)
        {
            var defenseVfxTask = PlayDefenseVfxAsync(player.Creature);
            __result = ChainTasks(__result, defenseVfxTask);
            return;
        }

        // Power 卡牌使用 Power 时间轴
        if (__instance.Type == CardType.Power)
        {
            var powerVfxTask = PlayPowerVfxAsync(player.Creature);
            __result = ChainTasks(__result, powerVfxTask);
            return;
        }

        // Skill 卡牌：Postfix 阶段 CurrentTarget 已设置
        var skillVfxTask = PlayVfxAsync(player.Creature, __instance.CurrentTarget, __instance.TargetType);
        __result = ChainTasks(__result, skillVfxTask);
    }

    /// <summary>
    /// 将两个 Task 串联：先等 original 完成，再等 vfx 完成。
    /// 这样 OnPlayWrapper 的调用者会等待 VFX 时间轴结束才继续。
    /// </summary>
    private static async Task ChainTasks(Task original, Task vfx)
    {
        try
        {
            await original;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] Original OnPlayWrapper task failed: {ex.Message}");
        }

        try
        {
            await vfx;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] VFX task failed: {ex.Message}");
        }
    }

    private static async Task PlayVfxAsync(Creature caster, Creature? target, TargetType targetType)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var casterNode = room.GetCreatureNode(caster);
        if (casterNode == null) return;

        try
        {
            // 使用 Skill 序列管理器，支持连续多张 Skill 牌循环播放 Spine 动画
            await ChizuruSkillSequenceManager.TriggerSkillAndWaitAsync(casterNode, target, targetType);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] Skill VFX error in OnPlayWrapper: {ex.Message}");
        }
    }

    private static async Task PlayPowerVfxAsync(Creature caster)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var casterNode = room.GetCreatureNode(caster);
        if (casterNode == null) return;

        try
        {
            await ChizuruPowerAnimator.PlayPowerTimelineAsync(casterNode);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] Power VFX error in OnPlayWrapper: {ex.Message}");
        }
    }

    private static async Task PlayDefenseVfxAsync(Creature caster)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var casterNode = room.GetCreatureNode(caster);
        if (casterNode == null) return;

        try
        {
            await ChizuruDefenseSequenceManager.TriggerDefenseAndWaitAsync(casterNode);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] Defense VFX error in OnPlayWrapper: {ex.Message}");
        }
    }
}
