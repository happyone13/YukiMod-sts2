using MegaCrit.Sts2.Core.Nodes.Screens.Shops;

namespace chizuruCharacter.chizuruCharacterCode.Character;

/// <summary>
///     Merchant room visuals node for Chizuru.
///     覆盖 _Ready 播放 victory 动画（Spine 没有 relaxed_loop）。
/// </summary>
public partial class ChizuruMerchantCharacter : NMerchantCharacter
{
    public override void _Ready()
    {
        // 不调用 base._Ready()，避免播放不存在的 relaxed_loop
        // 直接播放千鹤可用的 victory 动画
        PlayAnimation("victory", loop: true);
    }
}
