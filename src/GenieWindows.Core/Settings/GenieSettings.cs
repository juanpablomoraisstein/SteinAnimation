using GenieWindows.Core.Animation;
using GenieWindows.Core.Geometry;
using GenieWindows.Core.Layout;

namespace GenieWindows.Core.Settings;

public enum AnimationQuality
{
    /// <summary>Thin strips: smoothest curves.</summary>
    High,
    Balanced,

    /// <summary>Thicker strips: fewer DWM updates per frame.</summary>
    Performance,
}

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

    /// <summary>Master switch for the animations (the "Pause" command clears it).</summary>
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
    public AnimationQuality Quality { get; set; } = AnimationQuality.High;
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

    public double StripPixels => Quality switch
    {
        AnimationQuality.High => 3,
        AnimationQuality.Performance => 8,
        _ => 5,
    };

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
        Quality = Quality,
        StartMinimized = StartMinimized,
        Theme = Theme,
        RespectSystemReducedMotion = RespectSystemReducedMotion,
        ExcludedProcesses = [.. ExcludedProcesses],
        Monitors = Monitors.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase),
    };
}
