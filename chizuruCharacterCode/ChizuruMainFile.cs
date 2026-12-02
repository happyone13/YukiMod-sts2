using System;
using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Services;
using chizuruCharacter.chizuruCharacterCode.Settings;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using STS2RitsuLib;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Utils.Persistence;
using Logger = MegaCrit.Sts2.Core.Logging.Logger;

namespace chizuruCharacter;

/// <summary>
/// Built-in Chizuru skin initializer hosted inside YukiMod.
/// No [ModInitializer] or duplicate Harmony.PatchAll here; YukiMod.MainFile drives initialization.
/// </summary>
public static class ChizuruMainFile
{
    public const string ModId = "chizuruCharacter";
    public const string HostModId = YukiMod.MainFile.ModId;
    public const string SettingsDataKey = "chizuruSettings";
    public const string SettingsPageId = "chizuru-skin-settings";

    public static readonly Logger Logger = new(ModId, LogType.Generic);

    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized)
            return;
        _initialized = true;

        RegisterModSettings();
        ChizuruSkin.RegisterWithYukiMod();

        // 仅在千鹤皮肤激活时响应战斗生命周期（清理状态、预热 VFX、播放胜利姿态）
        RitsuLibFramework.SubscribeLifecycle<CombatStartingEvent>(evt =>
        {
            var me = LocalContext.GetMe(evt.RunState);
            if (ChizuruSkin.IsActiveFor(me))
            {
                ChizuruSkin.EnsurePreloaded();
                ChizuruCharacterHoverEffect.NotifyCombatEnded();
                ChizuruAnimationCoordinator.OnCombatEnd();
            }
        });

        RitsuLibFramework.SubscribeLifecycle<CombatVictoryEvent>(evt =>
        {
            var me = LocalContext.GetMe(evt.RunState);
            if (me == null || !ChizuruSkin.IsActiveFor(me))
                return;

            ChizuruCharacterHoverEffect.NotifyCombatEnded();
            if (NCombatRoom.Instance?.GetCreatureNode(me.Creature) is { Visuals: ChizuruCreatureVisuals } actor)
            {
                DeferVictory(actor);
            }
        });

        RitsuLibFramework.SubscribeLifecycle<CreatureDiedEvent>(evt =>
        {
            if (evt.WasRemovalPrevented || !evt.Creature.IsPlayer || !LocalContext.IsMe(evt.Creature))
                return;
            if (!ChizuruSkin.IsActiveFor(evt.Creature))
                return;

            ChizuruCharacterHoverEffect.NotifyCombatEnded();
            ChizuruAnimationCoordinator.OnCombatEnd();
        });

        RitsuLibFramework.SubscribeLifecycle<CombatEndedEvent>(_ =>
        {
            if (ChizuruSkin.IsActiveSkin())
            {
                ChizuruCharacterHoverEffect.NotifyCombatEnded();
                ChizuruAnimationCoordinator.OnCombatEnd();
            }
        });

        Logger.Info("Chizuru (CZN 1060) initialized as a built-in YukiMod optional skin.");
    }

    private static void DeferVictory(NCreature actor)
    {
        if (actor.GetTree() is not { } tree)
            return;

        ulong deadline = Time.GetTicksMsec() + 4500;
        void Poll()
        {
            if (GodotObject.IsInstanceValid(actor) && Time.GetTicksMsec() < deadline &&
                (ChizuruAnimationCoordinator.IsAttackPlaying || ChizuruAnimationCoordinator.IsSkillPlaying || UxTimeline.UxTimelineActive))
            {
                return;
            }

            tree.ProcessFrame -= Poll;
            if (GodotObject.IsInstanceValid(actor) && actor.Entity.IsAlive)
            {
                actor.SetAnimationTrigger("Victory");
            }
        }

        tree.ProcessFrame += Poll;
    }

    private static void RegisterModSettings()
    {
        using (RitsuLibFramework.BeginModDataRegistration(HostModId))
        {
            RitsuLibFramework.GetDataStore(HostModId).Register<ChizuruSettingsData>(
                key: SettingsDataKey,
                fileName: "chizuru_settings.json",
                scope: SaveScope.Global,
                defaultFactory: () => new ChizuruSettingsData(),
                autoCreateIfMissing: true);
        }

        var sfxVolumeBinding = ModSettingsBindings.Global<ChizuruSettingsData, double>(
            HostModId, SettingsDataKey,
            s => s.SfxVolume, (s, v) => s.SfxVolume = v);
        var voiceVolumeBinding = ModSettingsBindings.Global<ChizuruSettingsData, double>(
            HostModId, SettingsDataKey,
            s => s.VoiceVolume, (s, v) => s.VoiceVolume = v);
        var voiceEnabledBinding = ModSettingsBindings.Global<ChizuruSettingsData, bool>(
            HostModId, SettingsDataKey,
            s => s.VoiceEnabled, (s, v) => s.VoiceEnabled = v);
        var sfxEnabledBinding = ModSettingsBindings.Global<ChizuruSettingsData, bool>(
            HostModId, SettingsDataKey,
            s => s.SfxEnabled, (s, v) => s.SfxEnabled = v);

        var attackVfxBinding = ModSettingsBindings.Global<ChizuruSettingsData, bool>(
            HostModId, SettingsDataKey,
            s => s.AttackVfxEnabled, (s, v) => s.AttackVfxEnabled = v);
        var singleAttackVfxBinding = ModSettingsBindings.Global<ChizuruSettingsData, bool>(
            HostModId, SettingsDataKey,
            s => s.SingleAttackVfxEnabled, (s, v) => s.SingleAttackVfxEnabled = v);
        var allEnemiesAttackVfxBinding = ModSettingsBindings.Global<ChizuruSettingsData, bool>(
            HostModId, SettingsDataKey,
            s => s.AllEnemiesAttackVfxEnabled, (s, v) => s.AllEnemiesAttackVfxEnabled = v);

        var skillVfxBinding = ModSettingsBindings.Global<ChizuruSettingsData, bool>(
            HostModId, SettingsDataKey,
            s => s.SkillVfxEnabled, (s, v) => s.SkillVfxEnabled = v);
        var selfBuffSkillVfxBinding = ModSettingsBindings.Global<ChizuruSettingsData, bool>(
            HostModId, SettingsDataKey,
            s => s.SelfBuffSkillVfxEnabled, (s, v) => s.SelfBuffSkillVfxEnabled = v);
        var offensiveSkillVfxBinding = ModSettingsBindings.Global<ChizuruSettingsData, bool>(
            HostModId, SettingsDataKey,
            s => s.OffensiveSkillVfxEnabled, (s, v) => s.OffensiveSkillVfxEnabled = v);

        var powerVfxBinding = ModSettingsBindings.Global<ChizuruSettingsData, bool>(
            HostModId, SettingsDataKey,
            s => s.PowerVfxEnabled, (s, v) => s.PowerVfxEnabled = v);

        RitsuLibFramework.RegisterModSettings(
            HostModId,
            page => page
                .WithModDisplayName(ModSettingsText.Literal("千鹤"))
                .WithTitle(ModSettingsText.Literal("千鹤皮肤设置"))
                .WithDescription(ModSettingsText.Literal("千鹤皮肤的音频与战斗特效设置。"))
                .WithVisibleOnHostSurfaces(ModSettingsHostSurface.MainMenu | ModSettingsHostSurface.RunPause)
                .AddSection("audio", section => section
                    .WithTitle(ModSettingsText.Literal("音频"))
                    .AddToggle("voice_enabled", ModSettingsText.Literal("启用角色语音"), voiceEnabledBinding)
                    .AddSlider("voice_volume", ModSettingsText.Literal("语音音量"), voiceVolumeBinding, 0.0, 1.0, 0.05, v => $"{v * 100:F0}%")
                    .AddToggle("sfx_enabled", ModSettingsText.Literal("启用技能音效"), sfxEnabledBinding)
                    .AddSlider("sfx_volume", ModSettingsText.Literal("SFX 音量"), sfxVolumeBinding, 0.0, 1.0, 0.05, v => $"{v * 100:F0}%"))
                .AddSection("vfx_attack", section => section
                    .WithTitle(ModSettingsText.Literal("攻击特效"))
                    .AddToggle("attack_vfx", ModSettingsText.Literal("启用攻击特效"), attackVfxBinding)
                    .AddToggle("single_attack_vfx", ModSettingsText.Literal("单体攻击特效"), singleAttackVfxBinding)
                    .AddToggle("all_enemies_attack_vfx", ModSettingsText.Literal("群体攻击特效"), allEnemiesAttackVfxBinding))
                .AddSection("vfx_skill", section => section
                    .WithTitle(ModSettingsText.Literal("技能特效"))
                    .AddToggle("skill_vfx", ModSettingsText.Literal("启用技能特效"), skillVfxBinding)
                    .AddToggle("self_buff_skill_vfx", ModSettingsText.Literal("自身 Buff 技能特效"), selfBuffSkillVfxBinding)
                    .AddToggle("offensive_skill_vfx", ModSettingsText.Literal("对敌技能特效"), offensiveSkillVfxBinding))
                .AddSection("vfx_power", section => section
                    .WithTitle(ModSettingsText.Literal("能力特效"))
                    .AddToggle("power_vfx", ModSettingsText.Literal("启用能力特效"), powerVfxBinding)),
            SettingsPageId);
    }
}
