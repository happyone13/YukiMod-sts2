using cznlib.Presentation;
using cznlib.Warmup;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using YukiMod.YukiModCode.Mechanics.Settings;
using YukiMod.YukiModCode.Mechanics.Skins;
using YukiMod.YukiModCode.Services;
using YukiCharacterModel = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.YukiModCode.Mechanics.Vfx;

public static class YukiUxPresentation
{
    private const string SceneDir = "res://YukiMod/scenes/vfx/ux/";
    private const string OpeningNode = "YukiUxOpening";
    public const string ScenePath = SceneDir + "presentation.tscn";
    private static PackedScene? _scene;

    private static bool CanPresent(NCombatRoom room) =>
        GodotObject.IsInstanceValid(room) && !room.IsQueuedForDeletion() && NCombatRoom.Instance == room &&
        !CombatManager.Instance.IsOverOrEnding && YukiModSharedSettings.CombatEffectsEnabled &&
        YukiModSharedSettings.UltimateCinematicsEnabled;

    internal static Node? PrefetchOpening(NCombatRoom room) =>
        CznCinematicFirstDraw.PrefetchOpening(room, OpeningNode, SceneDir,
            () => !YukiSkinRegistry.ActiveUsesCustomCombatRuntime && CanPresent(room));

    public static void SeedScene(PackedScene? scene)
    {
        if (scene != null)
            _scene = scene;
    }

    public static void Preload()
    {
        if (YukiSkinRegistry.ActiveUsesCustomCombatRuntime || !YukiModSharedSettings.CombatEffectsEnabled || !YukiModSharedSettings.UltimateCinematicsEnabled) return;
        if (_scene != null) return;
        if (CznScenePrewarmer.TryTakeLoadedImmediate(ScenePath, out var preloaded) && preloaded != null)
        {
            _scene = preloaded;
            return;
        }
        _scene = ResourceLoader.Load<PackedScene>(ScenePath);
    }

    public static async Task PlayAsync(Creature caster, IEnumerable<Creature> targets, Func<bool, Task> onHit)
    {
        if (YukiReplayVisuals.ShouldSkip(caster))
        {
            await onHit(false);
            return;
        }

        var room = NCombatRoom.Instance;
        var actor = room != null && GodotObject.IsInstanceValid(room) && room.IsInsideTree() && !room.IsQueuedForDeletion()
            ? room.GetCreatureNode(caster)?.Visuals : null;
        if (!YukiModSharedSettings.CombatEffectsEnabled
            || !YukiModSharedSettings.UltimateCinematicsEnabled
            || caster.Player?.Character is not YukiCharacterModel
            || room == null || actor == null)
        {
            await onHit(false);
            return;
        }

        using var sampling = cznlib.Runtime.CznBenchmarkRuntime.BeginCinematic();
        if (YukiSkinRegistry.TryGetUxHandler(out var skinUxHandler) && skinUxHandler != null)
        {
            await skinUxHandler(caster, targets.ToArray(), onHit);
            return;
        }

        var skin = YukiSkinRegistry.ActiveSkin;
        await CznCinematicSession.PlayCombatAsync(room, caster, actor, targets,
            () => _scene ??= ResourceLoader.Load<PackedScene>(ScenePath),
            () => ReferenceEquals(skin, YukiSkinRegistry.ActiveSkin) &&
                  CanPresent(room),
            onStarted: () =>
            {
                YukiAudioService.TryPlayUxVoice(caster.Player);
                YukiAudioService.TryPlayUxSound(caster.Player);
            },
            onHit: played =>
            {
                if (played) YukiAudioService.SuppressNextDefaultAttackSfx(caster.Player);
                return onHit(played);
            },
            warn: message => MainFile.Logger.Warn($"[{ScenePath}] {message}"),
            opening: () => PrefetchOpening(room));
    }
}
