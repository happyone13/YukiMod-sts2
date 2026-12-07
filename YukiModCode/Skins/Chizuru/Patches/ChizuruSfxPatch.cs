using chizuruCharacter.chizuruCharacterCode.Services;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

/// <summary>
/// Patch SfxCmd.PlayDeath(Player player) — 千鹤皮肤死亡语音
/// （不按字符串拦截 SfxCmd.Play("chizuru")，避免与独立千鹤模组共用时劫持对方音效；
/// YukiMod 自身音效键均为 yuki_*，已由 SfxCmdYukiAudioPatch 隔离处理。）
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
