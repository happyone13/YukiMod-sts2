using System.Diagnostics;
using Godot;
using lin.Settings;

namespace lin.Diagnostics;

// Opt-in frame and operation observations. No value here is used to schedule
// gameplay work.
internal static class LinPerformanceDiagnostics
{
    private static readonly FrameTimingWindow Window = new();
    private static bool _hooked;
    private static bool _enabled;
    private static bool _paused;
    private static bool _observerFailed;
    private static long _previousFrame;
    private static long _previousSpikeLog;
    private static long _sequence;
    private static long _spikes;
    private static int _gc0;
    private static int _gc1;
    private static int _gc2;
    private static int _suppressed;
    private static long _vram;
    private static long _lastOperationAt;
    private static long _lastCardAt;
    private static string _lastOperation = "none";
    private static string _lastCard = "none";
    private static double _lastOperationMs = -1;
    private static long _logTicks;
    private static long _logCalls;

    internal static void EnsureProcessHook()
    {
        if (_hooked || Engine.GetMainLoop() is not SceneTree tree)
            return;

        tree.ProcessFrame += OnFrame;
        _hooked = true;
    }

    internal static void MarkOperation(string operation)
    {
        if (!LinTrace.IsPerformanceDiagnosticsEnabled)
            return;

        _lastOperation = operation;
        _lastOperationAt = Stopwatch.GetTimestamp();
        _lastOperationMs = -1;
    }

    internal static void MarkCard(string cardId)
    {
        if (!LinTrace.IsPerformanceDiagnosticsEnabled)
            return;

        _lastCard = cardId;
        _lastCardAt = Stopwatch.GetTimestamp();
        MarkOperation($"card_play:{cardId}");
    }

    internal static void Event(string eventName, string details = "")
    {
        if (LinTrace.IsPerformanceDiagnosticsEnabled)
            Write(eventName, details);
    }

    internal static void TimedEvent(string eventName, string operation, long started,
        string details = "")
    {
        if (!LinTrace.IsPerformanceDiagnosticsEnabled)
            return;

        _lastOperation = operation;
        _lastOperationAt = started;
        _lastOperationMs = ElapsedMs(started, Stopwatch.GetTimestamp());
        Write(eventName, FormattableString.Invariant(
            $"operation=\"{Quote(operation)}\" elapsed_ms={_lastOperationMs:F3} {details}"));
    }

    internal static void RecordSpawn(string path, long started, double instantiateMs,
        double addMs, double startupMs)
    {
        if (!LinTrace.IsPerformanceDiagnosticsEnabled)
            return;

        _lastOperation = $"vfx.spawn:{Path.GetFileNameWithoutExtension(path)}";
        _lastOperationAt = started;
        _lastOperationMs = ElapsedMs(started, Stopwatch.GetTimestamp());
        if (_lastOperationMs > 2)
        {
            Write("vfx.spawn",
                $"path=\"{Quote(path)}\" elapsed_ms={_lastOperationMs:F3} " +
                $"instantiate_ms={instantiateMs:F3} add_ms={addMs:F3} startup_ms={startupMs:F3}");
        }
    }

    private static void OnFrame()
    {
        try
        {
            bool enabled = LinTrace.IsPerformanceDiagnosticsEnabled;
            if (enabled != _enabled)
            {
                int discarded = Window.PendingFrames;
                _enabled = enabled;
                _paused = false;
                ResetSampling();
                LinRenderDiagnostics.Configure(enabled);
                if (enabled)
                {
                    _spikes = 0;
                    _logTicks = _logCalls = 0;
                    _lastOperation = _lastCard = "none";
                    _lastOperationAt = _lastCardAt = 0;
                    _lastOperationMs = -1;
                }

                var debug = LinVisualSettings.Read().Debug;
                Write("config",
                    $"performance={enabled} performance_switch={debug.PerformanceDiagnosticsEnabled} " +
                    $"vfx={debug.VfxDiagnosticsEnabled} card_play={debug.CardPlayDiagnosticsEnabled} " +
                    $"spine={debug.SpineDiagnosticsEnabled} audio={debug.AudioDiagnosticsEnabled} " +
                    $"frame_schema=lin_v1 frame_clock=stopwatch window_ms=2000 " +
                    $"slow_threshold_ms=33.334 spike_threshold_ms=40 spike_throttle_ms=250 " +
                    $"render_probe=phases_v1 discarded_frames={discarded}");
            }

            if (!_enabled)
                return;

            bool focused = DisplayServer.GetName() == "headless" || DisplayServer.WindowIsFocused();
            if (!focused)
            {
                if (!_paused)
                {
                    Write("frame.gap", $"reason=unfocused discarded_frames={Window.PendingFrames}");
                    ResetSampling();
                    _paused = true;
                }
                return;
            }

            if (_paused)
            {
                ResetSampling();
                _paused = false;
                Write("frame.resume", "reason=focused");
            }

            var now = Stopwatch.GetTimestamp();
            LinRenderDiagnostics.BeginProcess(now);
            LinRenderDiagnostics.Poll();
            int gc0 = GC.CollectionCount(0);
            int gc1 = GC.CollectionCount(1);
            int gc2 = GC.CollectionCount(2);
            long vram = (long)RenderingServer.GetRenderingInfo(
                RenderingServer.RenderingInfo.VideoMemUsed);

            if (_previousFrame != 0)
            {
                double frameMs = ElapsedMs(_previousFrame, now);
                if (frameMs > 40)
                {
                    _spikes++;
                    if (_previousSpikeLog == 0 ||
                        ElapsedMs(_previousSpikeLog, now) >= 250)
                    {
                        _previousSpikeLog = now;
                        Write("frame.spike",
                            $"number={_spikes} severity={(frameMs >= 100 ? "severe" : "hitch")} " +
                            $"frame_ms={frameMs:F2} gc_delta={gc0 - _gc0}/{gc1 - _gc1}/{gc2 - _gc2} " +
                            $"vram_delta_mb={(vram - _vram) / 1048576.0:F2} {FrameDetails(now)}");
                    }
                    else
                    {
                        _suppressed++;
                    }
                }

                if (Window.Add(frameMs, out var summary))
                {
                    Write("frame.window",
                        $"fps={summary.Fps:F1} avg_ms={summary.AverageMs:F2} " +
                        $"p95_ms={summary.P95Ms:F2} max_ms={summary.MaxMs:F2} " +
                        $"frames={summary.Frames} slow_frames={summary.SlowFrames} " +
                        $"suppressed_spikes={_suppressed} spike_count={_spikes} " +
                        $"duration_ms={summary.DurationMs:F3} " +
                        $"start_t={LinTrace.SecondsAt(now) - summary.DurationMs / 1000:F6} " +
                        $"end_t={LinTrace.SecondsAt(now):F6} vram_mb={vram / 1048576.0:F1} " +
                        $"{FrameDetails(now, true)}");
                    _suppressed = 0;
                }
            }

            _gc0 = gc0;
            _gc1 = gc1;
            _gc2 = gc2;
            _vram = vram;
            _previousFrame = now;
            _observerFailed = false;
        }
        catch
        {
            if (!_observerFailed)
                Write("frame.gap", $"reason=observer_error discarded_frames={Window.PendingFrames}");
            _observerFailed = true;
            ResetSampling();
        }
    }

    private static void ResetSampling()
    {
        _previousFrame = _previousSpikeLog = 0;
        Window.Reset();
        _suppressed = 0;
        LinRenderDiagnostics.Reset();
    }

    private static string FrameDetails(long now, bool flushRenderWindow = false)
    {
        return
            $"process_ms={Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000:F2} " +
            $"draws={Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):F0} " +
            $"objects={Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame):F0} " +
            $"primitives={Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame):F0} " +
            $"live_objects={Performance.GetMonitor(Performance.Monitor.ObjectCount):F0} " +
            $"live_nodes={Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):F0} " +
            $"live_resources={Performance.GetMonitor(Performance.Monitor.ObjectResourceCount):F0} " +
            $"orphan_nodes={Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount):F0} " +
            $"last_op=\"{Quote(_lastOperation)}\" last_op_ms={_lastOperationMs:F3} " +
            $"op_age_ms={(_lastOperationAt == 0 ? -1 : ElapsedMs(_lastOperationAt, now)):F1} " +
            $"last_card=\"{Quote(_lastCard)}\" " +
            $"card_age_ms={(_lastCardAt == 0 ? -1 : ElapsedMs(_lastCardAt, now)):F1} " +
            $"diag_log_calls={_logCalls} diag_log_ms={_logTicks * 1000.0 / Stopwatch.Frequency:F3} " +
            LinRenderDiagnostics.Details(now, flushRenderWindow);
    }

    private static void Write(string eventName, string details)
    {
        long started = Stopwatch.GetTimestamp();
        try
        {
            int sequence = (int)Interlocked.Increment(ref _sequence);
            Entry.Logger.Info(
                $"[lin][perf] seq={sequence:D6} t={LinTrace.SecondsAt(Stopwatch.GetTimestamp()):F6} " +
                $"event={eventName} {details}");
        }
        catch
        {
            // Diagnostics must not affect gameplay.
        }
        finally
        {
            _logTicks += Stopwatch.GetTimestamp() - started;
            _logCalls++;
        }
    }

    private static string Quote(string value) =>
        value.Replace('"', '\'').Replace('\r', ' ').Replace('\n', ' ');

    private static double ElapsedMs(long start, long end) =>
        (end - start) * 1000.0 / Stopwatch.Frequency;
}
