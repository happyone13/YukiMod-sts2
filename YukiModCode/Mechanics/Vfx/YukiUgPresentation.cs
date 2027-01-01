using cznlib.Presentation;
using cznlib.Warmup;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using YukiMod.YukiModCode.Mechanics.Settings;
using YukiMod.YukiModCode.Mechanics.Skins;
using YukiMod.YukiModCode.Services;
using YukiCharacterModel = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.YukiModCode.Mechanics.Vfx;

/// <summary>One card play owns one cinematic; the card retains all damage rules.</summary>
public static class YukiUgPresentation
{
    public const string ScenePath = "res://YukiMod/scenes/vfx/ug/presentation.tscn";
    private static PackedScene? _scene;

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
        if (YukiSkinRegistry.TryGetUgHandler(out var skinUgHandler) && skinUgHandler != null)
        {
            await skinUgHandler(caster, targets.ToArray(), onHit);
            return;
        }

        var skin = YukiSkinRegistry.ActiveSkin;
        await CznCinematicSession.PlayCombatAsync(room, caster, actor, targets,
            () => _scene ??= ResourceLoader.Load<PackedScene>(ScenePath),
            () => ReferenceEquals(skin, YukiSkinRegistry.ActiveSkin) &&
                  YukiModSharedSettings.CombatEffectsEnabled && YukiModSharedSettings.UltimateCinematicsEnabled,
            onStarted: () =>
            {
                YukiAudioService.TryPlayUgAttackVoice(caster.Player);
                YukiAudioService.TryPlayUgAttackSound(caster.Player);
            },
            onHit: played =>
            {
                if (played) YukiAudioService.SuppressNextDefaultAttackSfx(caster.Player);
                return onHit(played);
            },
            warn: message => MainFile.Logger.Warn($"[{ScenePath}] {message}"));
    }
}
