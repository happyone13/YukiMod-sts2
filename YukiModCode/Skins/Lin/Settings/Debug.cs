namespace lin.Settings;

/// <summary>
/// Persisted diagnostic switches. Every channel is opt-in so normal gameplay
/// does not pay for high-volume trace or frame sampling work.
/// </summary>
public sealed class Debug
{
    /// <summary>Records frame windows, slow frames, GC, VRAM, and render phases.</summary>
    public bool PerformanceDiagnosticsEnabled { get; set; } = false;

    /// <summary>Records attack, timeline, and VFX lifecycle events.</summary>
    public bool VfxDiagnosticsEnabled { get; set; } = false;

    /// <summary>Records card-play entry and routing information.</summary>
    public bool CardPlayDiagnosticsEnabled { get; set; } = false;

    /// <summary>Records Lin Spine animation changes and character movement.</summary>
    public bool SpineDiagnosticsEnabled { get; set; } = false;

    /// <summary>Records audio resources actually started by the Lin mod.</summary>
    public bool AudioDiagnosticsEnabled { get; set; } = false;
}
