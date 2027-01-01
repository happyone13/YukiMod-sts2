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
        var actor = room?.GetCreatureNode(caster)?.Visuals;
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

        Node? stage = null;
        bool prepared = false;
        try
        {
            try
            {
                _scene ??= ResourceLoader.Load<PackedScene>(ScenePath);
                stage = _scene?.Instantiate();
                if (stage != null)
                {
                    room.AddChild(stage);
                    prepared = await CznCinematicFirstDraw.PrepareAsync(stage, () =>
                            GodotObject.IsInstanceValid(room) && NCombatRoom.Instance == room &&
                            !CombatManager.Instance.IsOverOrEnding &&
                            YukiModSharedSettings.CombatEffectsEnabled &&
                            YukiModSharedSettings.UltimateCinematicsEnabled);
                    if (prepared)
                    {
                        var visuals = new Godot.Collections.Array<GodotObject>();
                        foreach (var target in targets.Where(t => t.IsAlive).OrderBy(t => room.GetCreatureNode(t)?.GlobalPosition.X))
                        {
                            var node = room.GetCreatureNode(target)?.Visuals;
                            if (node != null) visuals.Add(node);
                        }
                        stage.Call("begin", actor, visuals);
                        // Bind sound to the presentation epoch so resource loading
                        // cannot make audio lead the visuals on first use.
                        YukiAudioService.SuppressNextDefaultAttackSfx(caster.Player);
                        YukiAudioService.TryPlayUgAttackVoice(caster.Player);
                        YukiAudioService.TryPlayUgAttackSound(caster.Player);
                    }
                }
            }
            catch (Exception ex)
            {
                MainFile.Logger.Warn($"[UG] Presentation unavailable: {ex.Message}");
                Cleanup(stage);
                stage = null;
            }

            if (stage == null || !prepared)
            {
                await onHit(false);
                return;
            }

            var tree = room.GetTree();
            var config = stage.Get("config").AsGodotDictionary();
            double hit = config["hit"].AsDouble();
            double total = config["total"].AsDouble();
            bool hitFired = false;
            // The presentation and waits use the same real-time clock. Faster game
            // settings must not move damage ahead of the authored HIT beat.
            while (GodotObject.IsInstanceValid(stage) && GodotObject.IsInstanceValid(room)
                   && NCombatRoom.Instance == room && !CombatManager.Instance.IsOverOrEnding)
            {
                double elapsed = stage.Get("elapsed").AsDouble();
                if (!hitFired && elapsed >= hit)
                {
                    hitFired = true;
                    await onHit(true);
                }
                if (elapsed >= total) break;
                await stage.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }

            if (!hitFired && !CombatManager.Instance.IsOverOrEnding)
            {
                await onHit(false);
            }
        }
        finally
        {
            Cleanup(stage);
        }
    }

    private static void Cleanup(Node? stage)
    {
        if (stage == null || !GodotObject.IsInstanceValid(stage)) return;
        if (stage.HasMethod("finish")) stage.Call("finish");
        stage.QueueFree();
    }
}
