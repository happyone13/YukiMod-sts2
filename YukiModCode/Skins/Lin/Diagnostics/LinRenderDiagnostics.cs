using System.Diagnostics;
using Godot;

namespace lin.Diagnostics;

// Read-only render observers. These are CPU intervals and counters, not GPU timings.
internal static class LinRenderDiagnostics
{
    private static readonly object Gate = new();
    private static bool _enabled;
    private static bool _headless;
    private static bool _hasCounters;
    private static bool _available;
    private static long _started;
    private static long _ended;
    private static long _sequence;
    private static long _samples;
    private static long _processStarted;
    private static long _preparedAt;
    private static long _tailAt;
    private static long _tailSequence;
    private static long _tailSamples;
    private static double _lastMs;
    private static double _totalMs;
    private static double _maxMs;
    private static double _setupMs;
    private static double _prepareMs;
    private static double _prepareMaxMs;
    private static double _tailMs;
    private static double _tailMaxMs;
    private static Pipelines _previous;
    private static Pipelines _delta;
    private static Pipelines _window;

    private readonly record struct Pipelines(
        long Canvas, long Mesh, long Surface, long Draw, long Specialization)
    {
        internal Pipelines Since(Pipelines old) => new(
            Math.Max(0, Canvas - old.Canvas),
            Math.Max(0, Mesh - old.Mesh),
            Math.Max(0, Surface - old.Surface),
            Math.Max(0, Draw - old.Draw),
            Math.Max(0, Specialization - old.Specialization));

        internal Pipelines Plus(Pipelines other) => new(
            Canvas + other.Canvas,
            Mesh + other.Mesh,
            Surface + other.Surface,
            Draw + other.Draw,
            Specialization + other.Specialization);
    }

    internal static void Configure(bool enabled)
    {
        bool wasWatching = _enabled && !_headless;
        _enabled = enabled;
        _headless = enabled && DisplayServer.GetName() == "headless";
        bool watch = _enabled && !_headless;
        if (watch == wasWatching)
        {
            Reset();
            return;
        }

        if (watch)
        {
            RenderingServer.FramePreDraw += BeforeDraw;
            RenderingServer.FramePostDraw += AfterDraw;
        }
        else
        {
            RenderingServer.FramePreDraw -= BeforeDraw;
            RenderingServer.FramePostDraw -= AfterDraw;
        }
        Reset();
    }

    internal static void Reset()
    {
        _hasCounters = _available = false;
        _previous = _delta = _window = default;
        _setupMs = -1;
        lock (Gate)
        {
            _started = _ended = _sequence = _samples = 0;
            _processStarted = _preparedAt = 0;
            _tailAt = _tailSequence = _tailSamples = 0;
            _lastMs = _totalMs = _maxMs = 0;
            _prepareMs = _prepareMaxMs = _tailMs = _tailMaxMs = 0;
        }
    }

    internal static void BeginProcess(long now)
    {
        if (!_enabled || _headless)
            return;

        lock (Gate)
        {
            if (_ended != 0 && now >= _ended && _tailSequence != _sequence)
            {
                _tailMs = ElapsedMs(_ended, now);
                _tailMaxMs = Math.Max(_tailMaxMs, _tailMs);
                _tailAt = now;
                _tailSequence = _sequence;
                _tailSamples++;
            }
            _processStarted = now;
        }
    }

    private static void BeforeDraw()
    {
        long now = Stopwatch.GetTimestamp();
        lock (Gate)
        {
            if (!_enabled)
                return;
            if (_processStarted != 0)
            {
                _prepareMs = Math.Max(0, ElapsedMs(_processStarted, now));
                _prepareMaxMs = Math.Max(_prepareMaxMs, _prepareMs);
                _preparedAt = now;
                _processStarted = 0;
            }
            _started = now;
        }
    }

    private static void AfterDraw()
    {
        long now = Stopwatch.GetTimestamp();
        lock (Gate)
        {
            if (!_enabled || _started == 0)
                return;
            _lastMs = Math.Max(0, ElapsedMs(_started, now));
            _totalMs += _lastMs;
            _maxMs = Math.Max(_maxMs, _lastMs);
            _ended = now;
            _started = 0;
            _sequence++;
            _samples++;
        }
    }

    internal static void Poll()
    {
        if (!_enabled || _headless)
            return;

        try
        {
            var current = new Pipelines(
                (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsCanvas),
                (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsMesh),
                (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSurface),
                (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsDraw),
                (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSpecialization));
            _delta = _hasCounters ? current.Since(_previous) : default;
            _window = _window.Plus(_delta);
            _previous = current;
            _hasCounters = true;
            var setup = RenderingServer.GetFrameSetupTimeCpu();
            _setupMs = double.IsFinite(setup) && setup >= 0 ? setup : -1;
            _available = true;
        }
        catch
        {
            _available = _hasCounters = false;
            _setupMs = -1;
            _delta = default;
        }
    }

    internal static string Details(long now, bool flushWindow)
    {
        string status = _headless ? "headless" : _available ? "available" : "unavailable";
        double last, total, max, age, prepare, prepareAge, prepareMax, tail, tailAge, tailMax;
        long samples, sequence, tailSamples, tailSequence;
        lock (Gate)
        {
            last = _ended == 0 ? -1 : _lastMs;
            age = _ended == 0 ? -1 : Math.Max(0, ElapsedMs(_ended, now));
            total = _totalMs;
            max = _maxMs;
            samples = _samples;
            sequence = _sequence;
            prepare = _preparedAt == 0 ? -1 : _prepareMs;
            prepareAge = _preparedAt == 0 ? -1 : Math.Max(0, ElapsedMs(_preparedAt, now));
            prepareMax = _prepareMaxMs;
            tail = _tailAt == 0 ? -1 : _tailMs;
            tailAge = _tailAt == 0 ? -1 : Math.Max(0, ElapsedMs(_tailAt, now));
            tailMax = _tailMaxMs;
            tailSamples = _tailSamples;
            tailSequence = _tailSequence;
            if (flushWindow)
            {
                _totalMs = _maxMs = _prepareMaxMs = _tailMaxMs = 0;
                _samples = _tailSamples = 0;
            }
        }

        var window = _window;
        if (flushWindow)
            _window = default;
        return
            $"render_probe={status} render_setup_cpu_ms={_setupMs:F3} " +
            $"process_to_draw_ms={prepare:F3} process_to_draw_age_ms={prepareAge:F1} " +
            $"process_to_draw_window_max_ms={prepareMax:F3} render_phase_ms={last:F3} " +
            $"render_phase_age_ms={age:F1} render_phase_seq={sequence} " +
            $"render_window_samples={samples} render_window_ms={total:F3} " +
            $"render_window_max_ms={max:F3} post_draw_to_process_ms={tail:F3} " +
            $"post_draw_to_process_age_ms={tailAge:F1} post_draw_to_process_seq={tailSequence} " +
            $"post_draw_to_process_window_samples={tailSamples} " +
            $"post_draw_to_process_window_max_ms={tailMax:F3} " +
            $"pipe_delta={_delta.Canvas}/{_delta.Mesh}/{_delta.Surface}/{_delta.Draw}/{_delta.Specialization} " +
            $"pipe_window={window.Canvas}/{window.Mesh}/{window.Surface}/{window.Draw}/{window.Specialization}";
    }

    private static double ElapsedMs(long start, long end) =>
        (end - start) * 1000.0 / Stopwatch.Frequency;
}
