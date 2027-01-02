using System.Diagnostics;
using Godot;
using lin.Diagnostics;
using MegaCrit.Sts2.Core.Runs;
using YukiMod.YukiModCode.Mechanics.Settings;

namespace lin.Vfx;

// Godot owns the loader workers. Cache ownership, scene instances and drawing stay on the main thread.
internal static class LinPresentationWarmup
{
    private const string Body = $"{Entry.ResPath}/animations/czn_1018/model/1018_skel_data.tres";
    private const string Effects = $"{Entry.ResPath}/scenes/vfx";
    private const int MaxLoads = 2;
    private const double GateTimeoutSeconds = 45;
    // Keep native references even if the base game's asset cache disposes a shared C# wrapper.
    private static readonly Godot.Collections.Dictionary<string, Resource> Ready = new();
    private static readonly HashSet<string> Wanted = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Loading = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Failed = new(StringComparer.Ordinal);
    private static readonly LinOffscreenWarmup Offscreen = new();
    private static SceneTree? _tree;
    private static Session? _run;
    private static bool _clearRunPending;

    private sealed class Session(Node owner, string[] ordinary, string[] cinematic)
    {
        internal readonly Node Owner = owner;
        internal readonly string[] Cinematic = cinematic;
        internal readonly TaskCompletionSource Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly long Started = Stopwatch.GetTimestamp();
        internal readonly ulong FirstFrame = Engine.GetProcessFrames() + 1;
        internal Wave? Work = new("map", ordinary);
        internal LinWarmupBlackout? Curtain;
        internal ulong ReleasedAt;
    }

    private sealed class Wave(string name, string[] paths)
    {
        internal readonly string Name = name;
        internal readonly string[] Paths = paths;
        internal readonly long Started = Stopwatch.GetTimestamp();
        internal int NextLoad, NextDraw, Drawn, Skipped, DrawFailed;
        internal bool Announced;
    }

    internal static void WarmLobby()
    {
        if (Engine.GetMainLoop() is not SceneTree tree || Ready.ContainsKey(Body))
            return;
        Failed.Remove(Body);
        Wanted.Add(Body);
        Attach(tree);
        LinPerformanceDiagnostics.Event("warmup.lobby", "scope=character_spine");
    }

    internal static async Task WaitForMap(Task map, Node run)
    {
        Session? session = null;
        try
        {
            session = Begin(run);
        }
        catch (Exception ex)
        {
            Entry.Logger.Warn($"Lin could not start map warmup: {ex.Message}");
        }

        try
        {
            await map;
            if (session != null)
                await session.Gate.Task;
        }
        catch
        {
            if (session != null && session == _run)
                EndRun();
            throw;
        }
    }

    private static Session Begin(Node owner)
    {
        if (_run?.Owner == owner)
            return _run;
        if (_run != null)
            EndRun();
        if (_clearRunPending)
            ClearRunResources();

        var tree = owner.GetTree();
        if (YukiModSharedSettings.CombatEffectsEnabled)
            cznlib.Presentation.CznPresentation.PrewarmDashSteps();
        var scenes = ScenePaths(Effects)
            .Where(path => !path.StartsWith($"{Effects}/common/close_combat_step_", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).ToArray();
        var ordinary = scenes.Where(path => !IsCinematic(path))
            .OrderByDescending(path => path == LinBattleReady.ScenePath).ToArray();
        var cinematic = Enumerable.Range(0, 3).Select(i => $"{Entry.ResPath}/images/czn_1018/ux/cutin_{i}.webp")
            .Concat(scenes.Where(IsCinematic).OrderByDescending(path => path.Contains("_ug_", StringComparison.Ordinal)))
            .ToArray();
        if (ordinary.Length == 0)
            throw new InvalidOperationException("No Lin effects were found in the resource pack.");

        var entry = new Session(owner, ordinary, cinematic);
        _run = entry;
        try
        {
            owner.TreeExiting += EndRun;
            Attach(tree);
            if (DisplayServer.GetName() != "headless")
            {
                var curtain = new LinWarmupBlackout
                {
                    Name = "LinWarmupBlackout", Layer = 10000, ProcessMode = Node.ProcessModeEnum.Always
                };
                entry.Curtain = curtain;
                tree.Root.AddChild(curtain);
            }
            LinPerformanceDiagnostics.Event("warmup.map.begin",
                $"run={owner.GetInstanceId()} ordinary={ordinary.Length} cinematic_deferred={cinematic.Length}");
            return entry;
        }
        catch
        {
            EndRun();
            throw;
        }
    }

    private static IEnumerable<string> ScenePaths(string directory)
    {
        foreach (string entry in ResourceLoader.ListDirectory(directory))
        {
            if (entry.EndsWith('/'))
            {
                foreach (string child in ScenePaths($"{directory}/{entry.TrimEnd('/')}"))
                    yield return child;
            }
            else if (entry.EndsWith(".tscn", StringComparison.Ordinal))
                yield return $"{directory}/{entry}";
        }
    }

    private static bool IsCinematic(string path) =>
        path.Contains("/ux_attack/", StringComparison.Ordinal) || path.Contains("/ug_skill/", StringComparison.Ordinal) ||
        path.Contains("_ux_", StringComparison.Ordinal) || path.Contains("_ug_", StringComparison.Ordinal);

    private static void Attach(SceneTree tree)
    {
        if (_tree != null)
            return;
        _tree = tree;
        tree.ProcessFrame += Frame;
    }

    private static void Frame()
    {
        try
        {
            Tick(_tree!);
        }
        catch (Exception ex)
        {
            Entry.Logger.Warn($"Lin warmup fell back to on-demand loading: {ex.Message}");
            if (_run is { } run)
            {
                Offscreen.Stop();
                if (run.ReleasedAt == 0)
                    ReleaseMap(run);
                run.Work = null;
            }
            else
                Failed.Add(Body);
        }
        if (Loading.Count == 0 && !_clearRunPending && (_run == null || _run.Work == null) &&
            (!Wanted.Contains(Body) || IsSettled(Body)))
        {
            _tree!.ProcessFrame -= Frame;
            _tree = null;
        }
    }

    private static void Tick(SceneTree tree)
    {
        if (!cznlib.Warmup.CznWarmup.Enabled)
            Deactivate();
        else if (_run != null && !YukiModSharedSettings.CombatEffectsEnabled)
            StopMapWarmup();
        if (_clearRunPending)
            ClearRunResources();
        Harvest();
        if (Wanted.Contains(Body) && !IsSettled(Body))
            Request(Body);
        if (_run is not { Work: { } wave } run)
            return;

        ulong frame = Engine.GetProcessFrames();
        bool atMap = run.ReleasedAt == 0;
        if (atMap && Stopwatch.GetElapsedTime(run.Started).TotalSeconds >= GateTimeoutSeconds)
        {
            Entry.Logger.Warn("Lin map warmup timed out; unfinished resources will load on demand.");
            FinishWave(run, wave, "timeout");
            return;
        }
        if (frame < run.FirstFrame || (!atMap && frame < run.ReleasedAt + 2))
            return;

        bool busy = !atMap && (tree.Paused || RunManager.Instance.ActionExecutor?.IsRunning == true ||
                              (DisplayServer.GetName() != "headless" && tree.Root.GetProcessDeltaTime() > 0.04));
        if (busy)
        {
            Offscreen.Suspend();
            return;
        }
        if (!atMap && !wave.Announced)
        {
            wave.Announced = true;
            LinSpineGeometryCache.Begin();
            LinPerformanceDiagnostics.Event("warmup.cinematic.begin", $"assets={wave.Paths.Length}");
        }

        if (wave.NextLoad < wave.Paths.Length && Loading.Count < MaxLoads)
            Request(wave.Paths[wave.NextLoad++]);

        if (Offscreen.Active)
        {
            var result = Offscreen.Step();
            if (result == LinOffscreenWarmup.Result.Pending)
                return;
            if (result == LinOffscreenWarmup.Result.Drawn)
                wave.Drawn++;
            else
                wave.DrawFailed++;
            wave.NextDraw++;
            return;
        }

        if (wave.NextDraw < wave.Paths.Length)
        {
            string path = wave.Paths[wave.NextDraw];
            if (!IsSettled(path))
                return;
            if (Ready.TryGetValue(path, out var resource) && Offscreen.Begin(tree.Root, path, resource))
                return;
            wave.Skipped++;
            wave.NextDraw++;
            return;
        }
        if (atMap || LinSpineGeometryCache.Finish())
            FinishWave(run, wave, "settled");
    }

    private static void FinishWave(Session run, Wave wave, string result)
    {
        Offscreen.Stop();
        int loaded = wave.Paths.Count(Ready.ContainsKey);
        int failures = wave.Paths.Count(Failed.Contains);
        LinPerformanceDiagnostics.TimedEvent($"warmup.{wave.Name}.complete", wave.Name, wave.Started,
            $"result={result} assets={wave.Paths.Length} loaded={loaded} load_failed={failures} " +
            $"drawn={wave.Drawn} draw_failed={wave.DrawFailed} draw_skipped={wave.Skipped}");
        if (run.ReleasedAt == 0)
            ReleaseMap(run);
        else
            run.Work = null;
    }

    private static void ReleaseMap(Session run)
    {
        HideCurtain(run);
        run.ReleasedAt = Engine.GetProcessFrames();
        run.Work = YukiModSharedSettings.UltimateCinematicsEnabled ? new Wave("cinematic", run.Cinematic) : null;
        run.Gate.TrySetResult();
    }

    private static void HideCurtain(Session run)
    {
        if (run.Curtain is not { } curtain || !GodotObject.IsInstanceValid(curtain))
            return;
        curtain.Visible = false;
        curtain.QueueFree();
        run.Curtain = null;
    }

    internal static void Deactivate()
    {
        StopMapWarmup();
        Wanted.Remove(Body);
        Ready.Remove(Body);
        Failed.Remove(Body);
    }

    private static void StopMapWarmup()
    {
        // A skin change must unblock GenerateMap without cancelling the game's task.
        _run?.Gate.TrySetResult();
        EndRun();
    }

    private static void EndRun()
    {
        if (_run is not { } run)
            return;
        _run = null;
        run.Owner.TreeExiting -= EndRun;
        HideCurtain(run);
        Offscreen.Stop();
        // Coalesce the sweep and perform it after scene removal, not during TreeExiting.
        _clearRunPending = true;
        Attach(run.Owner.GetTree());
        run.Gate.TrySetCanceled();
    }

    private static void ClearRunResources()
    {
        _clearRunPending = false;
        var paths = Ready.Keys.Where(path => path != Body).ToArray();
        foreach (string path in paths)
            Ready.Remove(path);
        Wanted.RemoveWhere(path => path != Body);
        Failed.RemoveWhere(path => path != Body);
        LinSpineGeometryCache.Clear();
        LinPerformanceDiagnostics.Event("warmup.run.release", $"resources={paths.Length}");
    }

    private static bool IsSettled(string path) => Ready.ContainsKey(path) || Failed.Contains(path);

    private static void Request(string path)
    {
        Wanted.Add(path);
        if (IsSettled(path) || Loading.Contains(path) || Loading.Count >= MaxLoads)
            return;
        var result = ResourceLoader.LoadThreadedRequest(path, useSubThreads: false);
        if (result == Error.Ok)
            Loading.Add(path);
        else
            Fail(path, result.ToString());
    }

    private static void Harvest()
    {
        foreach (string path in Loading)
        {
            var status = ResourceLoader.LoadThreadedGetStatus(path);
            if (status == ResourceLoader.ThreadLoadStatus.InProgress)
                continue;
            Loading.Remove(path);
            if (status == ResourceLoader.ThreadLoadStatus.Loaded)
            {
                var resource = ResourceLoader.LoadThreadedGet(path);
                if (resource != null && Wanted.Contains(path))
                    Ready[path] = resource;
                else if (resource == null && Wanted.Contains(path))
                    Fail(path, "null resource");
            }
            else if (Wanted.Contains(path))
                Fail(path, status.ToString());
            break;
        }
    }

    // The map loader may already own a threaded request. Leave those paths with that loader.
    internal static cznlib.Warmup.CznScenePrewarmer.Playback Prefetch(IEnumerable<string> paths) =>
        new(paths.Where(path => !Ready.ContainsKey(path) && !Loading.Contains(path)));

    internal static T? Get<T>(string path, cznlib.Warmup.CznScenePrewarmer.Playback? playback = null) where T : Resource
    {
        if (Ready.TryGetValue(path, out var cached) && cached is T ready)
            return ready;
        if (playback?.Get<T>(path) is { } staged) return staged;
        if (!Loading.Contains(path) && !ResourceLoader.Exists(path))
            return null;

        long started = Stopwatch.GetTimestamp();
        bool inFlight = Loading.Remove(path);
        var resource = inFlight ? ResourceLoader.LoadThreadedGet(path) as T : ResourceLoader.Load<T>(path);
        if (resource != null && (_run != null || path == Body))
        {
            Wanted.Add(path);
            Ready[path] = resource;
            Failed.Remove(path);
        }
        LinPerformanceDiagnostics.TimedEvent("warmup.demand", path, started,
            $"in_flight={inFlight} loaded={resource != null}");
        return resource;
    }

    private static void Fail(string path, string reason)
    {
        Failed.Add(path);
        Entry.Logger.Warn($"Lin could not preload {path}: {reason}");
    }
}
