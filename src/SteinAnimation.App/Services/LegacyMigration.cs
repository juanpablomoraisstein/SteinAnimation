using System.IO;
using SteinAnimation.Core.Settings;
using SteinAnimation.Engine;
using SteinAnimation.Platform.OsServices;

namespace SteinAnimation.App.Services;

/// <summary>
/// Version 1.0.0 was called "Genie Windows". Closes it if it is still running (two engines would
/// animate the same windows), imports its settings and moves its start-with-Windows entry.
/// </summary>
public static class LegacyMigration
{
    private const string LegacyName = "GenieWindows";

    public static void Run(FileLog log, string executablePath)
    {
        try
        {
            CloseLegacyInstance(log);

            var legacySettings = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), LegacyName, "settings.json");
            if (SettingsStore.ImportLegacy(legacySettings, SettingsStore.DefaultPath))
            {
                log.Write(LogLevel.Info, "Imported settings from Genie Windows.");
            }

            var legacyStartup = new StartupRegistration(valueName: LegacyName);
            if (legacyStartup.IsRegistered())
            {
                var startInTray = new SettingsStore(SettingsStore.DefaultPath).Load().Settings.StartMinimized;
                new StartupRegistration().Enable(executablePath, startInTray);
                legacyStartup.Disable();
                log.Write(LogLevel.Info, "Moved the start-with-Windows entry from Genie Windows.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log.Write(LogLevel.Warning, $"Migration from Genie Windows was incomplete: {ex.Message}");
        }
    }

    private static void CloseLegacyInstance(FileLog log)
    {
        if (!Mutex.TryOpenExisting($@"Local\{LegacyName}.SingleInstance", out var mutex))
        {
            return;
        }

        using (mutex)
        {
            if (!EventWaitHandle.TryOpenExisting($@"Local\{LegacyName}.Exit", out var exit))
            {
                return;
            }

            using (exit)
            {
                exit.Set();
            }

            bool closed;
            try
            {
                closed = mutex.WaitOne(TimeSpan.FromSeconds(5));
            }
            catch (AbandonedMutexException)
            {
                closed = true;
            }

            if (closed)
            {
                mutex.ReleaseMutex();
            }

            log.Write(LogLevel.Info, closed ? "Closed the running Genie Windows." : "Genie Windows did not close in time.");
        }
    }
}
