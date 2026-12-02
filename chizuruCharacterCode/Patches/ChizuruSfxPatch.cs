using chizuruCharacter.chizuruCharacterCode.Services;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

/// <summary>
/// Patch SfxCmd.Play(string sfx, float volume) — 千鹤角色语音拦截与替换
/// </summary>
[HarmonyPatch(typeof(SfxCmd), nameof(SfxCmd.Play), typeof(string), typeof(float))]
public static class ChizuruSfxPlayPatch
{
    [HarmonyPrefix]
    private static bool Prefix(string sfx, float volume)
    {
        if (string.IsNullOrWhiteSpace(sfx))
            return true;

        var key = sfx.Trim().ToLowerInvariant();

        // 只处理千鹤相关音效，避免普通 UI 音效产生大量日志
        if (!key.Contains("chizuru"))
            return true;

        ChizuruMainFile.Logger.Debug($"[ChizuruSfxPatch] Prefix called: sfx={sfx}");

        // 拦截千鹤的攻击/施法音效，由我们自己播放
        if (key.Contains("attack") || key.Contains("cast"))
        {
            ChizuruMainFile.Logger.Info("[ChizuruSfxPatch] Intercepted attack/cast");
            return false;
        }

        // 拦截千鹤的死亡音效，由 Postfix 处理
        if (key.Contains("die") || key.Contains("death"))
        {
            ChizuruMainFile.Logger.Info("[ChizuruSfxPatch] Intercepted death");
            return false;
        }

        // 拦截千鹤的选择音效（角色选择界面），由 Postfix 处理
        if (key.Contains("select"))
        {
            ChizuruMainFile.Logger.Info("[ChizuruSfxPatch] Intercepted select");
            return false;
        }

        return true;
    }

    [HarmonyPostfix]
    private static void Postfix(string sfx, float volume)
    {
        if (string.IsNullOrWhiteSpace(sfx))
            return;

        var key = sfx.Trim().ToLowerInvariant();
        if (!key.Contains("chizuru"))
            return;

        // 如果在群体攻击动画播放期间，跳过攻击语音
        if (key.Contains("attack") && ChizuruGenericAttackPatch.IsAllEnemiesAttackActive())
            return;

        ChizuruAudioService.TryPlayFromSfxCmd(sfx, volume);
    }
}

/// <summary>
/// Patch SfxCmd.PlayDeath(Player player) — 千鹤死亡语音
/// </summary>
[HarmonyPatch(typeof(SfxCmd), nameof(SfxCmd.PlayDeath), typeof(Player))]
public static class ChizuruSfxPlayDeathPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Player player)
    {
        if (ChizuruAudioService.IsChizuruPlayer(player))
            return false; // 拦截原版死亡音效

        return true;
    }

    [HarmonyPostfix]
    private static void Postfix(Player player)
    {
        ChizuruAudioService.TryPlayDeath(player);
    }
}
