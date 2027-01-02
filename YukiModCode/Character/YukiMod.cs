using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Characters;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using STS2RitsuLib.Scaffolding.Characters;
using STS2RitsuLib.Scaffolding.Godot;
using YukiMod.YukiModCode.Cards;
using YukiMod.YukiModCode.Extensions;
using YukiMod.YukiModCode.Mechanics.Skins;
using YukiMod.YukiModCode.Relics;

namespace YukiMod.YukiModCode.Character;

public class YukiMod : ModCharacterTemplate<YukiModCardPool, YukiModRelicPool, YukiModPotionPool>
{
    public const string CharacterId = "YukiMod";

    public static readonly Color Color = new("9DD9D2");

    public override Color NameColor => Color;
    public override CharacterGender Gender => CharacterGender.Feminine;
    public override int StartingHp => 70;
    public override int StartingGold => 99;
    public override float AttackAnimDelay => 0.15f;
    public override float CastAnimDelay => 0.25f;

    [Obsolete("Legacy starter hook", false)]
    protected override IEnumerable<StartingDeckEntry> StartingDeckEntries =>
    [
        StartingDeckEntry.Of<StrikeYuki>(3),
        StartingDeckEntry.Of<DefendYuki>(5),
        StartingDeckEntry.Of<YaZhiZhunBei>(),
        StartingDeckEntry.Of<BaDao>()
    ];

    [Obsolete("Legacy starter hook", false)]
    protected override IEnumerable<Type> StartingRelicTypes =>
    [
        typeof(YukiStarterRelic)
    ];

    public override string CustomIconTexturePath =>
        YukiSkinRegistry.ActiveSkin.IconTexturePath ?? "res://YukiMod/images/charui/character_icon_yuki_name.png";
    public override string CustomCharacterSelectIconPath => "res://YukiMod/images/charui/char_select_char_yuki.png";
    public override string CustomCharacterSelectLockedIconPath => "res://YukiMod/images/charui/char_select_char_name_locked.png";
    public override string CustomMapMarkerPath =>
        YukiSkinRegistry.ActiveSkin.MapMarkerPath ?? "res://YukiMod/images/charui/map_marker_yuki_name.png";
    public override string CustomEnergyCounterPath => "res://scenes/combat/energy_counters/defect_energy_counter.tscn";
    public override Color EnergyLabelOutlineColor => Color.Color8(120, 190, 185);
    public override Color MapDrawingColor => Color.Color8(120, 190, 185);

    public override string CustomIconPath =>
        YukiSkinRegistry.ActiveSkin.IconPath ?? "res://YukiMod/scenes/yuki_icon.tscn";
    public override string? CustomVisualsPath =>
        YukiSkinRegistry.ActiveSkin.VisualsPath ?? YukiModInfo.DefaultCombatScene;
    public override string CustomRestSiteAnimPath =>
        YukiSkinRegistry.ActiveSkin.RestSiteAnimPath ?? "res://YukiMod/scenes/yuki_character_camp.tscn";
    public override string CustomMerchantAnimPath =>
        YukiSkinRegistry.ActiveSkin.MerchantAnimPath ?? "res://YukiMod/scenes/merchant/characters/yukimod_merchant.tscn";
    public override string? CustomCharacterSelectBgPath =>
        YukiSkinRegistry.ActiveSkin.CharacterSelectBgPath ?? "res://YukiMod/scenes/yuki_bg.tscn";
    public override string CustomArmPointingTexturePath => "multiplayer_hand_yuki_point.png".CharacterUiPath();
    public override string CustomArmRockTexturePath => "multiplayer_hand_yuki_rock.png".CharacterUiPath();
    public override string CustomArmPaperTexturePath => "multiplayer_hand_yuki_paper.png".CharacterUiPath();
    public override string CustomArmScissorsTexturePath => "multiplayer_hand_yuki_scissors.png".CharacterUiPath();
    public override string CustomAttackSfx => "yuki_attack";
    public override string CustomCastSfx => "yuki_cast";
    public override string CustomDeathSfx => "yuki_die";
    public override string? CustomCharacterSelectSfx =>
        YukiSkinRegistry.ActiveUsesCustomAudio ? null : "yuki_select";

    protected override NCreatureVisuals? TryCreateCreatureVisuals()
    {
        MainFile.PreloadCharacterEffects();
        return RitsuGodotNodeFactories.CreateFromScenePath<NCreatureVisuals>(CustomVisualsPath!);
    }

    public override List<string> GetArchitectAttackVfx() =>
    [
        "vfx/vfx_attack_blunt",
        "vfx/vfx_heavy_blunt",
        "vfx/vfx_attack_slash",
        "vfx/vfx_bloody_impact",
        "vfx/vfx_rock_shatter"
    ];

    // Other skins can repatch CharacterModel.GenerateAnimator after RitsuLib and bypass
    // its factory. Keep the virtual dispatch local to Yuki and use the same skin hook.
    public override CreatureAnimator GenerateAnimator(MegaSprite controller, Creature creature) =>
        SetupCustomCreatureAnimator(controller) ?? base.GenerateAnimator(controller, creature);

    protected override CreatureAnimator? SetupCustomCreatureAnimator(MegaSprite controller)
    {
        if (YukiSkinRegistry.TryCreateAnimator(controller, out var skinAnimator))
        {
            return skinAnimator;
        }

        AnimState idle = new("b_idle", isLooping: true);
        AnimState attack = new("attack_play1");
        AnimState cast = new("buff_play");
        AnimState hit = new("hit");
        AnimState dead = new("death");
        AnimState relaxed = new("camping", isLooping: true);

        attack.NextState = idle;
        cast.NextState = idle;
        hit.NextState = idle;

        CreatureAnimator animator = new(idle, controller);
        animator.AddAnyState("Idle", idle);
        animator.AddAnyState("Dead", dead);
        animator.AddAnyState("Hit", hit);
        animator.AddAnyState("Attack", attack);
        animator.AddAnyState("Cast", cast);
        animator.AddAnyState("Relaxed", relaxed);
        animator.AddAnyState("Revive", idle);
        return animator;
    }
}
