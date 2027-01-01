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
    private const ulong FirstFrameBudgetMs = 100;
    public const string ScenePath = SceneDir + "presentation.tscn";
    private static PackedScene? _scene;

    private static bool CanPresent(NCombatRoom room) =>
        GodotObject.IsInstanceValid(room) && !room.IsQueuedForDeletion() && NCombatRoom.Instance == room &&
        !CombatManager.Instance.IsOverOrEnding && YukiModSharedSettings.CombatEffectsEnabled &&
        YukiModSharedSettings.UltimateCinematicsEnabled;

    internal static Node? PrefetchOpening(NCombatRoom room)
    {
        if (YukiSkinRegistry.ActiveUsesCustomCombatRuntime || !CanPresent(room)) return null;
        if (room.GetNodeOrNull<Node>(OpeningNode) is { } existing)
            return existing.IsQueuedForDeletion() ? null : existing;
        var script = ResourceLoader.Load<GDScript>(SceneDir + "cutin_window.gd");
        if (script == null || !script.CanInstantiate()) return null;
        var opening = new Node { Name = OpeningNode };
        opening.SetScript(script);
        room.AddChild(opening);
        opening.Call("warm_opening", SceneDir + "timeline.json", Callable.From(() => CanPresent(room)));
        return opening;
    }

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
        if (YukiSkinRegistry.TryGetUxHandler(out var skinUxHandler) && skinUxHandler != null)
        {
            await skinUxHandler(caster, targets.ToArray(), onHit);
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
                    if (PrefetchOpening(room) is { } opening)
                        stage.Set("opening", opening);
                    stage.Set("keep_cutin", Callable.From(() => CanPresent(room)));
                    room.AddChild(stage);
                    bool Current() => CanPresent(room);
                    await WaitForOpeningAsync(stage, Current);
                    prepared = await CznCinematicFirstDraw.PrepareAsync(stage, Current);
                    if (prepared)
                    {
                        var visuals = new Godot.Collections.Array<GodotObject>();
                        foreach (var target in targets.Where(t => t.IsAlive).OrderBy(t => room.GetCreatureNode(t)?.GlobalPosition.X))
                        {
                            var node = room.GetCreatureNode(target)?.Visuals;
                            if (node != null) visuals.Add(node);
                        }
                        stage.Call("begin", actor, visuals);
                        // Voice, effects and visuals now share one authoritative T0.
                        YukiAudioService.SuppressNextDefaultAttackSfx(caster.Player);
                        YukiAudioService.TryPlayUxVoice(caster.Player);
                        YukiAudioService.TryPlayUxSound(caster.Player);
                    }
                }
            }
            catch (Exception ex)
            {
                MainFile.Logger.Warn($"[UX] Presentation unavailable: {ex.Message}");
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

    internal static async Task WaitForOpeningAsync(Node stage, Func<bool> isCurrent)
    {
        static bool Live(Node node) =>
            GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion() && node.IsInsideTree();

        if (!Live(stage) || !isCurrent() || stage.Get("window").AsGodotObject() is not Node window || !Live(window))
            return;
        var tree = stage.GetTree();
        // The stage and its clock stay stopped. Already-warm or failed frame 0 takes no extra frame.
        ulong deadline = Time.GetTicksMsec() + FirstFrameBudgetMs;
        using var textures = window.Get("textures").AsGodotDictionary();
        using var failed = window.Get("failed").AsGodotDictionary();
        while (window.Get("limit").AsInt32() > 0 && !textures.ContainsKey(0) && !failed.ContainsKey(0)
               && Time.GetTicksMsec() < deadline)
        {
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!Live(stage) || !Live(window) || !isCurrent()) return;
        }
    }

    private static void Cleanup(Node? stage)
    {
        if (stage == null || !GodotObject.IsInstanceValid(stage)) return;
        if (stage.HasMethod("finish")) stage.Call("finish");
        stage.QueueFree();
    }
}
