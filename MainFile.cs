using cznlib.Runtime;
using cznlib.Cards;
using Godot.Bridge;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using YukiMod.YukiModCode.Config;
using YukiMod.YukiModCode.Infrastructure;
using YukiMod.YukiModCode.Migration;
using YukiMod.YukiModCode.Mechanics.Animation;
using YukiMod.YukiModCode.Mechanics.Settings;
using YukiMod.YukiModCode.Mechanics.Skins;
using YukiMod.YukiModCode.Mechanics.Vfx;
using YukiMod.YukiModCode.Patches;
using YukiMod.YukiModCode.Telemetry;

namespace YukiMod;

[ModInitializer(nameof(Initialize))]
public static class MainFile
{
    public const string ModId = "YukiMod";
    private static bool _portraitsPreloaded;

    public static MegaCrit.Sts2.Core.Logging.Logger Logger { get; } = new(ModId, LogType.Generic);

    public static void Initialize()
    {
        var assembly = typeof(MainFile).Assembly;
        YukiSkinRegistry.Initialize();
        YukiSkinRegistry.ActiveSkinChanged += skin =>
        {
            if (!skin.UsesCustomCombatRuntime) return;
            YukiBattleVfxPrewarmer.Stop();
            CznRuntime.ReleaseRunScenes("res://YukiMod/scenes/vfx/");
            CznRuntime.ReleaseRunScenes("res://YukiMod/ArtWorks/modspine/tscn_point/effect_scenes/");
        };
        YukiRitsuMigration.Initialize();
        lin.Entry.Initialize();
        chizuruCharacter.ChizuruMainFile.Initialize();
        YukiTelemetryBootstrap.Initialize();
        ScriptManagerBridge.LookupScriptsInAssembly(assembly);
        GloomyEncounterSharedSettings.RegisterProvider(ModId);

        Harmony harmony = new(ModId);
        YukiSafeHarmonyPatcher.PatchAllIsolated(harmony, assembly);
        ModelIdDeduplicator.DeduplicateForMod("YUKIMOD_");
    }

    internal static void PreloadCharacterEffects()
    {
        if (!cznlib.Warmup.CznWarmup.Enabled) return;
        if (!_portraitsPreloaded && YukiModConfig.UseDynamicCardPortraits)
        {
            _portraitsPreloaded = true;
            CznCardSkinRegistry.PrewarmCardPortraits(ModId);
        }
        if (YukiModSharedSettings.CombatEffectsEnabled &&
            (YukiSkinRegistry.IsDefaultSkinActive || lin.Characters.LinSkin.IsActiveForYuki() ||
             chizuruCharacter.chizuruCharacterCode.Character.ChizuruSkin.IsActiveSkin()))
            cznlib.Presentation.CznPresentation.PrewarmDamageFeedback();
        if (YukiSkinRegistry.ActiveUsesCustomCombatRuntime)
        {
            YukiSkinRegistry.NotifyPreloadCombat();
            return;
        }
        if (YukiModSharedSettings.CombatEffectsEnabled)
        {
            cznlib.Presentation.CznPresentation.PrewarmDashSteps();
            if (YukiModSharedSettings.UltimateCinematicsEnabled)
            {
                CznRuntime.PrewarmRunScene(YukiUgPresentation.ScenePath);
                CznRuntime.PrewarmRunScene(YukiUxPresentation.ScenePath);
            }

            string[] paths = YukiMeleeTeleportAttackPatch.GetPreloadScenePaths()
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            foreach (var path in paths)
                CznRuntime.PrewarmRunScene(path);
        }
    }
}
