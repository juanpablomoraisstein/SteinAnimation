using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Layout;

namespace SteinAnimation.Core.Settings;

/// <summary>How finely the effect is drawn. Finer strips cost more DWM updates per frame.</summary>
/// <param name="StripPixels">Average strip thickness the mesh aims for.</param>
/// <param name="MaxStrips">Upper bound for large windows.</param>
/// <param name="SmoothEdges">Draw a half-transparent fringe between strips to hide the stair steps.</param>
public readonly record struct EffectDetail(double StripPixels, int MaxStrips, bool SmoothEdges);

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

/// <summary>Per-monitor overrides, keyed by monitor device name.</summary>
public sealed class MonitorSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Null means "use the global target mode".</summary>
    public TargetMode? TargetMode { get; set; }

    public MonitorSettings Clone() => new() { Enabled = Enabled, TargetMode = TargetMode };
}

/// <summary>User settings persisted as JSON. Always pass through <see cref="SettingsValidator"/> after loading.</summary>
public sealed class GenieSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Switch for the genie effect (the "Pause" command clears it). Does not affect <see cref="Dock"/>.</summary>
    public bool Enabled { get; set; } = true;

    public bool AnimateMinimize { get; set; } = true;
    public bool AnimateRestore { get; set; } = true;

    /// <summary>Base duration in milliseconds before applying <see cref="Speed"/>.</summary>
    public int DurationMs { get; set; } = 520;

    /// <summary>Speed multiplier: 2.0 plays twice as fast.</summary>
    public double Speed { get; set; } = 1.0;

    public double Intensity { get; set; } = 0.75;
    public double Curvature { get; set; } = 0.6;
    public EasingKind Easing { get; set; } = EasingKind.EaseInOutSine;
    public bool FadeOut { get; set; } = true;
    public TargetMode TargetMode { get; set; } = TargetMode.Auto;

    /// <summary>Effect quality, 0 (lightest) to 100 (finest edges).</summary>
    public int EffectQuality { get; set; } = 50;

    /// <summary>Anti-alias the curved edges. Doubles the number of DWM thumbnails, so it is off by default.</summary>
    public bool SmoothEdges { get; set; }

    /// <summary>
    /// Draw with Direct3D: continuous antialiased edges and less work than strips. Falls back to
    /// strips by itself when the PC does not support it. Also used by the dock effect.
    /// </summary>
    public bool GpuRendering { get; set; } = true;

    /// <summary>Dock Magnification: a separate effect with its own switch.</summary>
    public DockSettings Dock { get; set; } = new();

    public bool StartMinimized { get; set; } = true;
    public ThemePreference Theme { get; set; } = ThemePreference.System;

    /// <summary>When Windows "Animation effects" is turned off (accessibility), do not animate. Off by default: installing Genie is an explicit request for animations.</summary>
    public bool RespectSystemReducedMotion { get; set; }

    /// <summary>Process names (e.g. "game.exe") that are never animated.</summary>
    public List<string> ExcludedProcesses { get; set; } = [];

    public Dictionary<string, MonitorSettings> Monitors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public const int MinDurationMs = 120;
    public const int MaxDurationMs = 2000;
    public const double MinSpeed = 0.25;
    public const double MaxSpeed = 3.0;

    public double EffectiveDurationMs => Math.Clamp(DurationMs / Speed, 60, 8000);

    public GenieShape Shape => new(Intensity, Curvature, FadeOut);

    public EffectDetail Detail
    {
        get
        {
            var q = Math.Clamp(EffectQuality, 0, 100) / 100.0;

            // DWM composes every strip separately and its frame rate falls with their number
            // (docs/TESTING.md), so the count grows slowly up to the default and faster after it.
            return new EffectDetail(12 - 10 * q, (int)Math.Round(48 + 192 * q * q), SmoothEdges);
        }
    }

    public TargetMode TargetModeFor(string? monitorId) =>
        monitorId is not null && Monitors.TryGetValue(monitorId, out var m) && m.TargetMode is { } mode ? mode : TargetMode;

    public bool IsMonitorEnabled(string? monitorId) =>
        monitorId is null || !Monitors.TryGetValue(monitorId, out var m) || m.Enabled;

    public GenieSettings Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        Enabled = Enabled,
        AnimateMinimize = AnimateMinimize,
        AnimateRestore = AnimateRestore,
        DurationMs = DurationMs,
        Speed = Speed,
        Intensity = Intensity,
        Curvature = Curvature,
        Easing = Easing,
        FadeOut = FadeOut,
        TargetMode = TargetMode,
        EffectQuality = EffectQuality,
        SmoothEdges = SmoothEdges,
        GpuRendering = GpuRendering,
        Dock = Dock?.Clone()!,
        StartMinimized = StartMinimized,
        Theme = Theme,
        RespectSystemReducedMotion = RespectSystemReducedMotion,
        ExcludedProcesses = [.. ExcludedProcesses],
        Monitors = Monitors.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase),
    };
}
