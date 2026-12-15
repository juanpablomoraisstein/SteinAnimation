using System.Globalization;
using System.IO;
using SteinAnimation.Engine;

namespace SteinAnimation.App.Services;

/// <summary>
/// Small local log file (%LOCALAPPDATA%\SteinAnimation\logs). Never sent anywhere. Rotates at 1 MB.
/// Debug messages are dropped unless STEIN_DEBUG_LOG=1.
/// </summary>
public sealed class FileLog : IEngineLog
{
    private const long MaxBytes = 1024 * 1024;
    private readonly object _gate = new();
    private readonly string _path;
    private readonly bool _debug = Environment.GetEnvironmentVariable("STEIN_DEBUG_LOG") == "1";

    public FileLog(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "stein-animation.log");
    }

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteinAnimation", "logs");

    public void Write(LogLevel level, string message)
    {
        if (level == LogLevel.Debug && !_debug)
        {
            return;
        }

        var line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
        lock (_gate)
        {
            try
            {
                var info = new FileInfo(_path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Move(_path, _path + ".1", overwrite: true);
                }

                File.AppendAllText(_path, line);
            }
            catch (IOException)
            {
                // Logging must never break the app.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
