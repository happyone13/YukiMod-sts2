using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Nodes.RestSite;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

/// <summary>
///     千鹤休息站动画补丁。
///     NRestSiteCharacter._Ready() 会尝试播放 overgrowth_loop，但千鹤 Spine 没有此动画。
///     Postfix 在原版 _Ready() 执行完毕后，替换 Spine 动画为千鹤可用的 fallback。
///     【注意】不能跳过原版 _Ready，因为它初始化了 _controlRoot、_selectionReticle 等关键字段，
///     跳过会导致 FlipX() 等方法 NullReferenceException，休息站无法显示选项。
/// </summary>
[HarmonyPatch(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter._Ready))]
public static class ChizuruRestSitePatch
{
    private static readonly string[] RestFallbacks = ["camping", "b_idle", "idle"];

    /// <summary>
    /// Postfix：原版 _Ready 已执行完毕（所有字段已初始化），
    /// 替换千鹤场景的 Spine 动画为可用的 fallback。
    /// </summary>
    [HarmonyPostfix]
    private static void Postfix(NRestSiteCharacter __instance)
    {
        if (!IsChizuruScene(__instance))
            return;

        // 原版 _Ready 已执行，替换动画为千鹤可用的 fallback
        foreach (Node child in __instance.GetChildren())
        {
            if (child is not Node2D node2D)
                continue;

            TryPlayFirstAvailable(node2D, RestFallbacks, loop: true);
        }
    }

    private static bool IsChizuruScene(Node node)
    {
        if (node is chizuruCharacter.chizuruCharacterCode.Character.ChizuruRestSiteCharacter)
            return true;

        string path = node.SceneFilePath ?? string.Empty;
        return path.Contains("YukiMod/skins/chizuru/scenes/rest_site", System.StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryPlayFirstAvailable(Node2D node, string[] candidates, bool loop)
    {
        MegaSprite sprite;
        try
        {
            sprite = new MegaSprite(node);
        }
        catch
        {
            return false;
        }

        foreach (string anim in candidates)
        {
            bool hasAnimation;
            try
            {
                hasAnimation = sprite.HasAnimation(anim);
            }
            catch
            {
                return false;
            }

            if (!hasAnimation)
                continue;

            sprite.GetAnimationState().SetAnimation(anim, loop);
            GD.Print($"[chizuruCharacter] RestSite: playing {anim}");
            return true;
        }

        return false;
    }
}
