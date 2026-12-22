using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace YukiMod.YukiModCode.Mechanics.Vfx;

/// <summary>
/// Frame-budgeted threaded scene prewarmer inspired by Smoother-StS2's SharedVisualPreload.
/// Decodes PackedScenes off the main thread via ResourceLoader.LoadThreadedRequest,
/// caps concurrency and per-frame claim cost, and automatically yields during slow frames.
/// </summary>
internal static class YukiBudgetedScenePrewarmer
{
    private const int MaxInFlight = 2;
    private const int MaxClaimsPerFrame = 1;
    private const double MaxFrameBudgetMs = 2.0;
    private const double SlowFrameThresholdMs = 33.3;

    private sealed class WorkItem(string path, string typeHint)
    {
        public string Path { get; } = path;
        public string TypeHint { get; } = typeHint;
        public List<Action<Resource>> Callbacks { get; } = new(2);
    }

    private static readonly object Sync = new();
    private static readonly Queue<WorkItem> Pending = new();
    private static readonly List<WorkItem> InFlight = new(MaxInFlight);
    private static readonly Dictionary<string, WorkItem> Known = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Completed = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Failed = new(StringComparer.Ordinal);
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    private static SceneTree? _hookedTree;
    private static long _lastFrameTicks;
    private static int _totalEnqueued;
    private static int _totalLoaded;
    private static int _totalFailed;

    public static void Enqueue(string? path, Action<PackedScene>? onLoaded = null)
    {
        EnqueueResource(
            path,
            "PackedScene",
            onLoaded != null
                ? res =>
                {
                    if (res is PackedScene scene)
                        onLoaded(scene);
                }
                : null);
    }

    public static void EnqueueResource(string? path, string typeHint, Action<Resource>? onLoaded = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        string normalizedHint = string.IsNullOrWhiteSpace(typeHint) ? string.Empty : typeHint;

        lock (Sync)
        {
            if (Completed.Contains(path) || Failed.Contains(path))
                return;

            if (Known.TryGetValue(path, out var existing))
            {
                if (onLoaded != null)
                    existing.Callbacks.Add(onLoaded);
                return;
            }

            var item = new WorkItem(path, normalizedHint);
            if (onLoaded != null)
                item.Callbacks.Add(onLoaded);
            Known[path] = item;
            Pending.Enqueue(item);
            _totalEnqueued++;
        }

        EnsurePumpAttached();
    }

    public static void EnqueueRange(IEnumerable<string> paths, Action<string, PackedScene>? onLoaded = null)
    {
        if (paths == null)
            return;

        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
                continue;
            string captured = path;
            Enqueue(captured, onLoaded != null ? scene => onLoaded(captured, scene) : null);
        }
    }

    public static void CancelAndResetPrefix(string pathPrefix)
    {
        if (string.IsNullOrWhiteSpace(pathPrefix))
            return;

        lock (Sync)
        {
            if (Pending.Count > 0)
            {
                int count = Pending.Count;
                for (int i = 0; i < count; i++)
                {
                    var item = Pending.Dequeue();
                    if (item.Path.StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        item.Callbacks.Clear();
                        Known.Remove(item.Path);
                    }
                    else
                    {
                        Pending.Enqueue(item);
                    }
                }
            }

            for (int i = InFlight.Count - 1; i >= 0; i--)
            {
                var item = InFlight[i];
                if (item.Path.StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    item.Callbacks.Clear();
                    Known.Remove(item.Path);
                    InFlight.RemoveAt(i);
                }
            }

            Completed.RemoveWhere(p => p.StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase));
            Failed.RemoveWhere(p => p.StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase));
        }

        DetachPumpIfIdle();
    }

    public static bool TryTakeLoadedImmediate(string path, out PackedScene? scene)
    {
        scene = null;
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            var status = ResourceLoader.LoadThreadedGetStatus(path);
            if (status == ResourceLoader.ThreadLoadStatus.Loaded)
            {
                scene = ResourceLoader.LoadThreadedGet(path) as PackedScene;
                if (scene != null)
                {
                    MarkCompletedExternal(path, scene);
                    return true;
                }
            }
        }
        catch
        {
            // Fall through to normal synchronous load.
        }

        return false;
    }

    public static bool IsCompletedOrFailed(string path)
    {
        lock (Sync)
        {
            return Completed.Contains(path) || Failed.Contains(path);
        }
    }

    private static void MarkCompletedExternal(string path, PackedScene scene)
    {
        List<Action<Resource>>? callbacks = null;
        lock (Sync)
        {
            if (Completed.Add(path))
                _totalLoaded++;
            if (Known.TryGetValue(path, out var item))
            {
                callbacks = new List<Action<Resource>>(item.Callbacks);
                item.Callbacks.Clear();
                Known.Remove(path);
                InFlight.Remove(item);
            }
        }

        InvokeCallbacks(callbacks, scene);
    }

    private static void EnsurePumpAttached()
    {
        if (_hookedTree != null && GodotObject.IsInstanceValid(_hookedTree))
            return;

        if (Engine.GetMainLoop() is not SceneTree tree || !GodotObject.IsInstanceValid(tree))
            return;

        _hookedTree = tree;
        _lastFrameTicks = Stopwatch.GetTimestamp();
        tree.ProcessFrame += OnProcessFrame;
    }

    private static void DetachPumpIfIdle()
    {
        bool isEmpty;
        int loaded;
        int total;
        int failed;
        lock (Sync)
        {
            isEmpty = Pending.Count == 0 && InFlight.Count == 0;
            loaded = _totalLoaded;
            total = _totalEnqueued;
            failed = _totalFailed;
        }

        if (!isEmpty)
            return;

        if (_hookedTree != null)
        {
            if (GodotObject.IsInstanceValid(_hookedTree))
                _hookedTree.ProcessFrame -= OnProcessFrame;
            _hookedTree = null;
        }

        if (total > 0)
        {
            MainFile.Logger.Info(
                $"[{YukiModInfo.ModId}] Budgeted background prewarm complete. loaded={loaded}/{total}, failed={failed}");
        }
    }

    private static void OnProcessFrame()
    {
        long nowTicks = Stopwatch.GetTimestamp();
        double frameDeltaMs = _lastFrameTicks > 0 ? (nowTicks - _lastFrameTicks) * TicksToMs : 16.0;
        _lastFrameTicks = nowTicks;

        // Busy/hitch gate: skip claiming or queuing new loads right after a slow frame.
        if (frameDeltaMs > SlowFrameThresholdMs)
            return;

        long budgetStart = nowTicks;
        int claims = 0;

        for (int i = InFlight.Count - 1; i >= 0; i--)
        {
            if (claims >= MaxClaimsPerFrame || (Stopwatch.GetTimestamp() - budgetStart) * TicksToMs >= MaxFrameBudgetMs)
                break;

            WorkItem item;
            lock (Sync)
            {
                if (i >= InFlight.Count)
                    continue;
                item = InFlight[i];
            }

            ResourceLoader.ThreadLoadStatus status;
            try
            {
                status = ResourceLoader.LoadThreadedGetStatus(item.Path);
            }
            catch
            {
                status = ResourceLoader.ThreadLoadStatus.Failed;
            }

            if (status == ResourceLoader.ThreadLoadStatus.InProgress)
                continue;

            Resource? resource = null;
            if (status == ResourceLoader.ThreadLoadStatus.Loaded)
            {
                try
                {
                    resource = ResourceLoader.LoadThreadedGet(item.Path);
                }
                catch
                {
                    resource = null;
                }
            }

            List<Action<Resource>> callbacks;
            lock (Sync)
            {
                InFlight.Remove(item);
                Known.Remove(item.Path);
                callbacks = new List<Action<Resource>>(item.Callbacks);
                item.Callbacks.Clear();

                if (resource != null)
                {
                    if (Completed.Add(item.Path))
                        _totalLoaded++;
                }
                else
                {
                    if (Failed.Add(item.Path))
                        _totalFailed++;
                }
            }

            if (resource != null)
                InvokeCallbacks(callbacks, resource);

            claims++;
        }

        // Refill background worker slots up to MaxInFlight within remaining frame budget.
        while ((Stopwatch.GetTimestamp() - budgetStart) * TicksToMs < MaxFrameBudgetMs)
        {
            WorkItem? next = null;
            lock (Sync)
            {
                if (InFlight.Count >= MaxInFlight || Pending.Count == 0)
                    break;

                while (Pending.Count > 0)
                {
                    var candidate = Pending.Dequeue();
                    if (Completed.Contains(candidate.Path) || Failed.Contains(candidate.Path))
                        continue;
                    next = candidate;
                    break;
                }
            }

            if (next == null)
                break;

            Error err;
            try
            {
                err = ResourceLoader.Exists(next.Path)
                    ? ResourceLoader.LoadThreadedRequest(
                        next.Path,
                        next.TypeHint,
                        useSubThreads: false,
                        cacheMode: ResourceLoader.CacheMode.Reuse)
                    : Error.FileNotFound;
            }
            catch
            {
                err = Error.Failed;
            }

            lock (Sync)
            {
                if (err == Error.Ok)
                {
                    InFlight.Add(next);
                }
                else
                {
                    Known.Remove(next.Path);
                    if (Failed.Add(next.Path))
                        _totalFailed++;
                }
            }
        }

        DetachPumpIfIdle();
    }

    private static void InvokeCallbacks(List<Action<Resource>>? callbacks, Resource resource)
    {
        if (callbacks == null || callbacks.Count == 0)
            return;

        for (int i = 0; i < callbacks.Count; i++)
        {
            try
            {
                callbacks[i](resource);
            }
            catch
            {
                // Ignore individual cache-seed callback failures.
            }
        }
    }
}
