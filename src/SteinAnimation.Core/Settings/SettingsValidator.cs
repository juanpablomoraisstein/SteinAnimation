using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Layout;

namespace SteinAnimation.Core.Settings;

/// <summary>Sanitizes settings that may come from a hand-edited or corrupted file.</summary>
public static class SettingsValidator
{
    public const int MaxExcludedProcesses = 128;
    public const int MaxMonitors = 32;
    private const int MaxNameLength = 260;

    /// <summary>Returns a valid copy of <paramref name="input"/> and the list of corrections made.</summary>
    public static (GenieSettings Settings, IReadOnlyList<string> Issues) Normalize(GenieSettings? input)
    {
        var issues = new List<string>();
        if (input is null)
        {
            issues.Add("Settings missing; defaults used.");
            return (new GenieSettings(), issues);
        }

        var s = input.Clone();
        var d = new GenieSettings();

        s.SchemaVersion = GenieSettings.CurrentSchemaVersion;
        s.DurationMs = ClampInt(s.DurationMs, GenieSettings.MinDurationMs, GenieSettings.MaxDurationMs, nameof(s.DurationMs), issues);
        s.Speed = ClampDouble(s.Speed, GenieSettings.MinSpeed, GenieSettings.MaxSpeed, d.Speed, nameof(s.Speed), issues);
        s.Intensity = ClampDouble(s.Intensity, 0, 1, d.Intensity, nameof(s.Intensity), issues);
        s.Curvature = ClampDouble(s.Curvature, 0, 1, d.Curvature, nameof(s.Curvature), issues);
        s.Easing = ValidEnum(s.Easing, d.Easing, nameof(s.Easing), issues);
        s.TargetMode = ValidEnum(s.TargetMode, d.TargetMode, nameof(s.TargetMode), issues);
        s.EffectQuality = ClampInt(s.EffectQuality, 0, 100, nameof(s.EffectQuality), issues);
        s.Theme = ValidEnum(s.Theme, d.Theme, nameof(s.Theme), issues);

        s.Dock ??= new DockSettings();
        s.Dock.Intensity = ClampDouble(s.Dock.Intensity, 0, 1, d.Dock.Intensity, "Dock.Intensity", issues);
        s.Dock.Radius = ClampDouble(s.Dock.Radius, DockSettings.MinRadius, DockSettings.MaxRadius, d.Dock.Radius, "Dock.Radius", issues);
        s.Dock.Speed = ClampDouble(s.Dock.Speed, 0, 1, d.Dock.Speed, "Dock.Speed", issues);
        s.Dock.Smoothness = ClampDouble(s.Dock.Smoothness, 0, 1, d.Dock.Smoothness, "Dock.Smoothness", issues);

        var names = new List<string>();
        foreach (var raw in s.ExcludedProcesses ?? [])
        {
            var name = NormalizeProcessName(raw);
            if (name is null)
            {
                issues.Add($"Invalid excluded process '{raw}' removed.");
                continue;
            }

            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(name);
            }
        }

        if (names.Count > MaxExcludedProcesses)
        {
            issues.Add($"Too many excluded processes; kept the first {MaxExcludedProcesses}.");
            names = names.Take(MaxExcludedProcesses).ToList();
        }

        s.ExcludedProcesses = names;

        var monitors = new Dictionary<string, MonitorSettings>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in s.Monitors ?? [])
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > MaxNameLength || value is null)
            {
                issues.Add("Invalid monitor entry removed.");
                continue;
            }

            if (monitors.Count >= MaxMonitors)
            {
                issues.Add($"Too many monitor entries; kept {MaxMonitors}.");
                break;
            }

            var copy = value.Clone();
            if (copy.TargetMode is { } mode && !Enum.IsDefined(mode))
            {
                issues.Add($"Invalid target mode for monitor '{key}' reset.");
                copy.TargetMode = null;
            }

            monitors[key.Trim()] = copy;
        }

        s.Monitors = monitors;
        return (s, issues);
    }

    /// <summary>
    /// Reduces user input such as "C:\Apps\Game.exe" or " game " to a bare executable name
    /// ("Game.exe"). Returns null when the value cannot be a process name.
    /// </summary>
    public static string? NormalizeProcessName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var name = raw.Trim().Trim('"');
        var slash = name.LastIndexOfAny(['\\', '/']);
        if (slash >= 0)
        {
            name = name[(slash + 1)..];
        }

        if (name.Length == 0 || name.Length > MaxNameLength || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return null;
        }

        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name += ".exe";
        }

        return name;
    }

    private static int ClampInt(int value, int min, int max, string name, List<string> issues)
    {
        if (value >= min && value <= max)
        {
            return value;
        }

        issues.Add($"{name} out of range ({value}); clamped.");
        return Math.Clamp(value, min, max);
    }

    private static double ClampDouble(double value, double min, double max, double fallback, string name, List<string> issues)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            issues.Add($"{name} is not a number; default used.");
            return fallback;
        }

        if (value >= min && value <= max)
        {
            return value;
        }

        issues.Add($"{name} out of range ({value}); clamped.");
        return Math.Clamp(value, min, max);
    }

    private static T ValidEnum<T>(T value, T fallback, string name, List<string> issues)
        where T : struct, Enum
    {
        if (Enum.IsDefined(value))
        {
            return value;
        }

        issues.Add($"{name} has unknown value '{value}'; default used.");
        return fallback;
    }
}
