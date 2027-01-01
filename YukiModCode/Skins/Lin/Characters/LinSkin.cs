using Godot;
using lin.Patches;
using lin.Vfx;
using cznlib.Runtime;
using MegaCrit.Sts2.Core.Models;
using YukiMod.YukiModCode.Mechanics.Skins;

namespace lin.Characters;

internal static class LinSkin
{
    internal const string CombatScenePath = $"{Entry.ResPath}/scenes/characters/lin_character.tscn";
    internal const string CharacterSelectBgPath = $"{Entry.ResPath}/scenes/characters/lin_character_select_bg.tscn";
    private const string MerchantAnimPath = $"{Entry.ResPath}/scenes/characters/lin_merchant.tscn";
    private const string RestSiteAnimPath = $"{Entry.ResPath}/scenes/characters/lin_rest_site.tscn";
    private const string IconPath = $"{Entry.ResPath}/scenes/characters/lin_icons.tscn";
    private const string Faces = $"{Entry.ResPath}/images/czn_1018/face/character";

    internal static bool IsLinCharacter(CharacterModel? character) =>
        character != null && string.Equals(character.VisualsPath, CombatScenePath, StringComparison.OrdinalIgnoreCase);

    internal static bool IsActiveForYuki() =>
        string.Equals(YukiSkinRegistry.ActiveSkin.Id, Entry.SkinId, StringComparison.OrdinalIgnoreCase);

    internal static void RegisterWithYukiMod()
    {
        YukiSkinRegistry.ActiveSkinChanged += skin =>
        {
            if (skin.Id != Entry.SkinId)
            {
                LinPresentationWarmup.Deactivate();
                CznRuntime.ReleaseRunScenes("res://YukiMod/skins/lin/");
            }
        };
        YukiSkinRegistry.RegisterSkin(new YukiSkinDefinition
        {
            Id = Entry.SkinId,
            DisplayName = "凛",
            VisualsPath = CombatScenePath,
            MerchantAnimPath = MerchantAnimPath,
            RestSiteAnimPath = RestSiteAnimPath,
            CharacterSelectBgPath = CharacterSelectBgPath,
            IconPath = IconPath,
            PortraitPath = $"{Entry.ResPath}/animations/czn_1018/face/portrait/1018_skel_data.tres",
            PreviewTexturePath = $"{Faces}/portrait_character_crop_half_1018.png",
            IconTexturePath = $"{Faces}/face_character_1018.png",
            MapMarkerPath = $"{Faces}/bookmark_face_character_map_1018.png",
            UsesCustomCombatRuntime = true,
            UsesCustomAudio = true,
            CreateAnimator = LinAnimatorPatch.CreateAnimator,
            PlayUgAsync = LinUgAttack.PlayCardCinematicAsync,
            PlayUxAsync = LinUxAttack.PlayCardCinematicAsync,
            OnSelectBgHidden = StopSelectBgFeedback,
            OnPreloadCombat = LinPresentationWarmup.WarmLobby,
        });
    }

    private static void StopSelectBgFeedback(Control bg)
    {
        if (bg is LinCharacterSelectBackground linBg)
        {
            linBg.StopLobbyFeedback();
        }
    }
}
