using Microsoft.Win32;

namespace SteinAnimation.Platform.OsServices;

/// <summary>
/// Start-with-Windows through the per-user "Run" registry key: the official mechanism, visible and
/// controllable in Task Manager → Startup apps, no administrator rights, no scheduled tasks.
/// </summary>
public sealed class StartupRegistration
{
    public const string DefaultKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "SteinAnimation";
    public const string TrayArgument = "--tray";

    private readonly string _keyPath;
    private readonly string _valueName;

    public StartupRegistration(string keyPath = DefaultKeyPath, string valueName = DefaultValueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(valueName);
        _keyPath = keyPath;
        _valueName = valueName;
    }

    public static string BuildCommand(string executablePath, bool startInTray = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        if (executablePath.Contains('"', StringComparison.Ordinal))
        {
            throw new ArgumentException("Executable path must not contain quotes.", nameof(executablePath));
        }

        return startInTray ? $"\"{executablePath}\" {TrayArgument}" : $"\"{executablePath}\"";
    }

    public bool IsEnabled(string executablePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(_keyPath, writable: false);
        return key?.GetValue(_valueName) is string value
            && value.StartsWith($"\"{executablePath}\"", StringComparison.OrdinalIgnoreCase);
    }

    public bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_keyPath, writable: false);
        return key?.GetValue(_valueName) is string;
    }

    public void Enable(string executablePath, bool startInTray = true)
    {
        var command = BuildCommand(executablePath, startInTray);
        using var key = Registry.CurrentUser.CreateSubKey(_keyPath, writable: true);
        key.SetValue(_valueName, command, RegistryValueKind.String);
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_keyPath, writable: true);
        key?.DeleteValue(_valueName, throwOnMissingValue: false);
    }
}
