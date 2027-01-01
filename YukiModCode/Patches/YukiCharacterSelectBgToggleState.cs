using cznlib.Skins;

namespace YukiMod.YukiModCode.Patches;

public static class YukiCharacterSelectBgToggleState
{
    public static bool UseAltBg
    {
        get => CznSkins.GetActiveChoice(YukiModInfo.CharacterId)?.BackgroundId != "main";
        set => CznSkins.TrySelectBackground(YukiModInfo.CharacterId, value ? "alt" : "main", out _);
    }
}
