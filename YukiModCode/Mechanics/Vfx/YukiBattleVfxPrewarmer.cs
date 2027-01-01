using cznlib.Warmup;
using System.Diagnostics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using YukiMod.YukiModCode.Mechanics.Animation;
using YukiMod.YukiModCode.Mechanics.Settings;
using YukiMod.YukiModCode.Mechanics.Skins;
using YukiCharacter = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.YukiModCode.Mechanics.Vfx;

[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom._Ready))]
public static class YukiBattleVfxPrewarmer
{
    private const float WarmAlpha = 0.001f;
    private const double SlowFrameThresholdMs = 33.3;
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
    private static int _generation;

    internal static void Stop() => Interlocked.Increment(ref _generation);

    [HarmonyPostfix]
    public static void Postfix(NCombatRoom __instance)
    {
        int generation = Interlocked.Increment(ref _generation);
        if (YukiSkinRegistry.ActiveUsesCustomCombatRuntime ||
            !YukiModSharedSettings.CombatEffectsEnabled ||
            __instance == null ||
            !GodotObject.IsInstanceValid(__instance))
        {
            return;
        }

        RunAsync(__instance, generation);
    }

    private static async void RunAsync(NCombatRoom room, int generation)
    {
        int warmed = 0;
        int failed = 0;
        try
        {
            await NextFrame(room);
            if (!IsCurrent(room, generation))
                return;
            await NextFrame(room);
            if (!IsCurrent(room, generation) ||
                !room.CreatureNodes.Any(node => node.Entity?.Player?.Character is YukiCharacter))
                return;

            YukiUxPresentation.PrefetchOpening(room);
            string[] scenePaths = YukiMeleeTeleportAttackPatch.GetPreloadScenePaths()
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            foreach (string scenePath in scenePaths)
            {
                if (!IsCurrent(room, generation))
                    return;

                // Let the background threaded loader decode the PackedScene off the main thread first.
                int waitFrames = 0;
                while (!ChaosOneShotVfx.IsSceneCached(scenePath) &&
                       !CznScenePrewarmer.IsCompletedOrFailed(scenePath) &&
                       waitFrames < 20)
                {
                    await NextFrame(room);
                    if (!IsCurrent(room, generation))
                        return;
                    waitFrames++;
                }

                // Yield an extra frame if the previous frame spiked (>33ms) so warming never stacks a hitch.
                await WaitForIdleFrame(room, generation);
                if (!IsCurrent(room, generation))
                    return;

                // Deep warmup must never switch to blocking playback after the wait budget.
                if (!ChaosOneShotVfx.IsSceneCached(scenePath))
                    continue;

                bool back = scenePath.EndsWith("_b.tscn", StringComparison.Ordinal) ||
                            scenePath.EndsWith("/step_target_move.tscn", StringComparison.Ordinal);
                Node parent = back ? room.BackCombatVfxContainer : room.CombatVfxContainer;
                var instance = ChaosOneShotVfx.WarmInstance(scenePath, parent, WarmAlpha);
                if (instance == null)
                {
                    failed++;
                    await NextFrame(room);
                    continue;
                }

                long instanceGeneration = instance.Generation;
                try
                {
                    if (instance.Spines.Count > 0)
                        warmed++;
                    else
                        failed++;

                    await NextFrame(room);
                    if (!IsCurrent(room, generation))
                        return;
                    await NextFrame(room);
                    if (!IsCurrent(room, generation))
                        return;
                }
                finally
                {
                    instance.Return(instanceGeneration);
                }
                await NextFrame(room);
            }

            if (IsCurrent(room, generation))
            {
                MainFile.Logger.Info(
                    $"[{YukiModInfo.ModId}] Battle deep VFX prewarm complete. warmed={warmed}/{scenePaths.Length}, failed={failed}.");
            }
        }
        catch (Exception ex)
        {
            if (IsCurrent(room, generation))
                MainFile.Logger.Info($"[{YukiModInfo.ModId}] Battle deep VFX prewarm stopped. ex={ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool IsCurrent(NCombatRoom room, int generation)
    {
        return cznlib.Warmup.CznWarmup.Enabled && generation == Volatile.Read(ref _generation) &&
               !YukiSkinRegistry.ActiveUsesCustomCombatRuntime && YukiModSharedSettings.CombatEffectsEnabled &&
               GodotObject.IsInstanceValid(room) && room.IsInsideTree() && !room.IsQueuedForDeletion() &&
               ReferenceEquals(NCombatRoom.Instance, room) &&
               room.CombatVfxContainer != null &&
               GodotObject.IsInstanceValid(room.CombatVfxContainer);
    }

    private static async Task WaitForIdleFrame(NCombatRoom room, int generation)
    {
        for (int tries = 0; tries < 4; tries++)
        {
            long start = Stopwatch.GetTimestamp();
            await NextFrame(room);
            if (!IsCurrent(room, generation))
                return;
            if ((Stopwatch.GetTimestamp() - start) * TicksToMs <= SlowFrameThresholdMs)
                return;
        }
    }

    private static async Task NextFrame(Node node)
    {
        SceneTree? tree = node.GetTree();
        if (tree != null)
            await node.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }
}
