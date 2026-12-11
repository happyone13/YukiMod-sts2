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
    private static bool _characterEffectsPreloaded;

    public static MegaCrit.Sts2.Core.Logging.Logger Logger { get; } = new(ModId, LogType.Generic);

    public static void Initialize()
    {
        var assembly = typeof(MainFile).Assembly;
        YukiSkinRegistry.Initialize();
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
        if (YukiSkinRegistry.ActiveUsesCustomCombatRuntime)
        {
            YukiSkinRegistry.NotifyPreloadCombat();
            return;
        }
        if (_characterEffectsPreloaded)
            return;
        _characterEffectsPreloaded = true;

        if (YukiModSharedSettings.CombatEffectsEnabled)
        {
            if (YukiModSharedSettings.UltimateCinematicsEnabled)
            {
                YukiBudgetedScenePrewarmer.Enqueue(YukiUgPresentation.ScenePath, YukiUgPresentation.SeedScene);
                YukiBudgetedScenePrewarmer.Enqueue(YukiUxPresentation.ScenePath, YukiUxPresentation.SeedScene);
            }

            string[] paths = YukiMeleeTeleportAttackPatch.GetPreloadScenePaths()
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            YukiBudgetedScenePrewarmer.EnqueueRange(paths, static (path, scene) =>
            {
                ChaosOneShotVfx.SeedScene(path, scene);
                ChaosSpineVfxInstance.SeedScene(path, scene);
            });
        }

        if (YukiModConfig.UseDynamicCardPortraits)
        {
            YukiBudgetedScenePrewarmer.EnqueueRange(
                YukiCardSpinePortraitPatch.GetDynamicPortraitScenePaths(),
                YukiCardSpinePortraitPatch.SeedScene);
        }

        Logger.Info($"[{ModId}] Scheduled budgeted background VFX & dynamic portrait prewarm.");
    }
}
