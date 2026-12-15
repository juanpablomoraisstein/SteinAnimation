using SteinAnimation.Core.Settings;

namespace SteinAnimation.Core.Policy;

/// <summary>Facts about a top-level window, gathered by the platform layer.</summary>
public sealed record WindowCandidate
{
    public required string ClassName { get; init; }

    /// <summary>Executable file name, or null when the process could not be queried (e.g. elevated).</summary>
    public string? ProcessName { get; init; }
    public int ProcessId { get; init; }
    public bool IsVisible { get; init; }
    public bool IsChild { get; init; }
    public bool IsToolWindow { get; init; }
    public bool IsLayered { get; init; }
    public bool IsCloaked { get; init; }

    /// <summary>Non-zero when the window uses SetWindowDisplayAffinity (DRM, password managers…).</summary>
    public uint DisplayAffinity { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public enum SkipReason
{
    None,
    Disabled,
    Excluded,
    SystemWindow,
    ProtectedContent,
    TooSmall,
    NotTopLevel,
    OwnProcess,
    Inaccessible,
}

public sealed record PolicyDecision(bool Animate, bool CanHideForRestore, SkipReason Reason)
{
    public static PolicyDecision Skip(SkipReason reason) => new(false, false, reason);
}

/// <summary>Decides which windows may be animated. Pure logic so it can be unit-tested.</summary>
public static class WindowPolicy
{
    public const int MinimumSize = 80;

    /// <summary>Shell, lock-screen, credential and elevation UI: never touched.</summary>
    private static readonly HashSet<string> BlockedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "consent.exe",
        "LogonUI.exe",
        "LockApp.exe",
        "CredentialUIBroker.exe",
        "CredentialEnrollmentManager.exe",
        "SecurityHealthSystray.exe",
        "UserAccountControlSettings.exe",
        "ShellExperienceHost.exe",
        "StartMenuExperienceHost.exe",
        "SearchHost.exe",
        "SearchApp.exe",
    };

    private static readonly HashSet<string> BlockedClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
        "Credential Dialog Xaml Host",
        "XamlExplorerHostIslandWindow",
        "ForegroundStaging",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
    };

    /// <summary>Hosts whose content lives in another process; changing their styles is unsafe.</summary>
    private static readonly HashSet<string> NoHideClasses = new(StringComparer.Ordinal)
    {
        "ApplicationFrameWindow",
    };

    public static PolicyDecision Evaluate(WindowCandidate window, GenieSettings settings, int ownProcessId)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return PolicyDecision.Skip(SkipReason.Disabled);
        }

        if (window.ProcessId == ownProcessId)
        {
            return PolicyDecision.Skip(SkipReason.OwnProcess);
        }

        if (window.IsChild || window.IsToolWindow)
        {
            return PolicyDecision.Skip(SkipReason.NotTopLevel);
        }

        if (BlockedClasses.Contains(window.ClassName)
            || (window.ProcessName is { } p && BlockedProcesses.Contains(p)))
        {
            return PolicyDecision.Skip(SkipReason.SystemWindow);
        }

        if (window.ProcessName is { } name
            && settings.ExcludedProcesses.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return PolicyDecision.Skip(SkipReason.Excluded);
        }

        if (window.DisplayAffinity != 0)
        {
            return PolicyDecision.Skip(SkipReason.ProtectedContent);
        }

        if (window.Width < MinimumSize || window.Height < MinimumSize)
        {
            return PolicyDecision.Skip(SkipReason.TooSmall);
        }

        // Unknown process (usually elevated): animate the read-only thumbnail, but never modify the window.
        var canHide = window.ProcessName is not null
            && !window.IsLayered
            && !window.IsCloaked
            && !NoHideClasses.Contains(window.ClassName);

        return new PolicyDecision(true, canHide, SkipReason.None);
    }
}
