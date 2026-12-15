using System.IO;
using SteinAnimation.Core.Settings;
using SteinAnimation.Engine;
using SteinAnimation.Platform.OsServices;

namespace SteinAnimation.App.Services;

/// <summary>Composition root: owns settings, both effect engines and start-up registration.</summary>
public sealed class AppController : IDisposable
{
    private readonly SettingsStore _store;
    private readonly StartupRegistration _startup = new();

    public AppController(FileLog log)
    {
        Log = log;
        LegacyMigration.Run(log, ExecutablePath);
        _store = new SettingsStore(SettingsStore.DefaultPath);
        var loaded = _store.Load();
        Settings = loaded.Settings;
        foreach (var issue in loaded.Issues)
        {
            log.Write(LogLevel.Warning, $"Settings: {issue}");
        }

        Engine = new GenieEngine(log, new RecoveryStore(RecoveryStore.DefaultPath));
        Dock = new DockMagnifier(log);
    }

    public event EventHandler? SettingsChanged;

    public FileLog Log { get; }

    public GenieEngine Engine { get; }

    public DockMagnifier Dock { get; }

    public GenieSettings Settings { get; private set; }

    public string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "SteinAnimation.exe");

    public string? StartError { get; private set; }

    public void StartEngine()
    {
        try
        {
            Engine.RecoverFromPreviousRun();
            Engine.Start(Settings);
        }
        catch (InvalidOperationException ex)
        {
            StartError = ex.InnerException?.Message ?? ex.Message;
            Log.Write(LogLevel.Error, $"Engine start failed: {ex}");
        }

        Dock.Start(Settings);
    }

    /// <summary>Validates, applies to the engine and persists new settings.</summary>
    public void Apply(GenieSettings settings)
    {
        var (valid, issues) = SettingsValidator.Normalize(settings);
        foreach (var issue in issues)
        {
            Log.Write(LogLevel.Warning, $"Settings: {issue}");
        }

        Settings = valid;
        Engine.ApplySettings(valid);
        Dock.ApplySettings(valid);
        try
        {
            _store.Save(valid);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write(LogLevel.Error, $"Could not save settings: {ex.Message}");
        }

        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Keeps the start-up command in sync with "start minimized in the tray".</summary>
    public void RefreshStartupCommand()
    {
        if (IsStartWithWindowsEnabled)
        {
            SetStartWithWindows(true);
        }
    }

    public void SetDockEnabled(bool enabled)
    {
        var s = Settings.Clone();
        s.Dock.Enabled = enabled;
        Apply(s);
    }

    /// <summary>Pauses or resumes the genie effect only.</summary>
    public void SetPaused(bool paused)
    {
        var s = Settings.Clone();
        s.Enabled = !paused;
        Apply(s);
    }

    public bool IsStartWithWindowsEnabled => _startup.IsEnabled(ExecutablePath);

    public void SetStartWithWindows(bool enabled)
    {
        try
        {
            if (enabled)
            {
                _startup.Enable(ExecutablePath, Settings.StartMinimized);
            }
            else
            {
                _startup.Disable();
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Write(LogLevel.Error, $"Could not change start-up registration: {ex.Message}");
        }
    }

    public void Dispose()
    {
        Dock.Dispose();
        Engine.Dispose();
    }
}
