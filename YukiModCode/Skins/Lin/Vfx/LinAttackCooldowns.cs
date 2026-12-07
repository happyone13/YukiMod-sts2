using Godot;

namespace lin.Vfx;

internal static class LinAttackCooldowns
{
    private static ulong? _lastUxStartedMsec;
    private static ulong? _lastUgStartedMsec;

    internal static bool IsUxCoolingDown(double seconds) => IsCoolingDown(_lastUxStartedMsec, seconds);
    internal static bool IsUgCoolingDown(double seconds) => IsCoolingDown(_lastUgStartedMsec, seconds);

    internal static void MarkUxStarted() => _lastUxStartedMsec = Time.GetTicksMsec();
    internal static void MarkUgStarted() => _lastUgStartedMsec = Time.GetTicksMsec();

    private static bool IsCoolingDown(ulong? lastStartedMsec, double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0 || lastStartedMsec is not { } startedMsec)
            return false;

        return Time.GetTicksMsec() - startedMsec < (ulong)(seconds * 1000d);
    }
}
