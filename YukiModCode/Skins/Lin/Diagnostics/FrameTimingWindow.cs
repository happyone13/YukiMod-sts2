namespace lin.Diagnostics;

// Matches the reference two-second window and nearest-rank p95 definition.
internal sealed class FrameTimingWindow
{
    internal const double WindowMs = 2000;
    internal const double SlowFrameMs = 33.334;
    private readonly List<double> _samples = new(256);
    private double _total;
    private double _maximum;
    private int _slowFrames;

    internal int PendingFrames => _samples.Count;

    internal readonly record struct Summary(
        int Frames, double AverageMs, double MaxMs, double P95Ms, int SlowFrames, double DurationMs)
    {
        internal double Fps => AverageMs > 0 ? 1000 / AverageMs : 0;
    }

    internal bool Add(double frameMs, out Summary summary)
    {
        summary = default;
        if (!double.IsFinite(frameMs) || frameMs <= 0)
            return false;

        _samples.Add(frameMs);
        _total += frameMs;
        _maximum = Math.Max(_maximum, frameMs);
        if (frameMs > SlowFrameMs)
            _slowFrames++;
        if (_total < WindowMs)
            return false;

        _samples.Sort();
        int index = Math.Max(0, (int)Math.Ceiling(_samples.Count * 0.95) - 1);
        summary = new Summary(_samples.Count, _total / _samples.Count, _maximum,
            _samples[index], _slowFrames, _total);
        Reset();
        return true;
    }

    internal void Reset()
    {
        _samples.Clear();
        _total = _maximum = 0;
        _slowFrames = 0;
    }
}
