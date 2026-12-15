using System.Text.Json;
using System.Text.Json.Serialization;

namespace GenieWindows.Core.Settings;

public sealed record SettingsLoadResult(GenieSettings Settings, IReadOnlyList<string> Issues, bool WasCorrupt);

/// <summary>Loads and saves <see cref="GenieSettings"/> as JSON with atomic writes.</summary>
public sealed class SettingsStore
{
    /// <summary>Settings files above this size are rejected as corrupt.</summary>
    public const long MaxFileBytes = 256 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();

    public SettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    public string FilePath { get; }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GenieWindows", "settings.json");

    public SettingsLoadResult Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
            {
                return new SettingsLoadResult(new GenieSettings(), [], false);
            }

            try
            {
                var info = new FileInfo(FilePath);
                if (info.Length > MaxFileBytes)
                {
                    throw new InvalidDataException("Settings file is too large.");
                }

                var json = File.ReadAllText(FilePath);
                var parsed = JsonSerializer.Deserialize<GenieSettings>(json, JsonOptions)
                    ?? throw new InvalidDataException("Settings file is empty.");
                var (settings, issues) = SettingsValidator.Normalize(parsed);
                return new SettingsLoadResult(settings, issues, false);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException)
            {
                QuarantineCorruptFile();
                return new SettingsLoadResult(new GenieSettings(), [$"Settings file was invalid and has been reset: {ex.Message}"], true);
            }
        }
    }

    public void Save(GenieSettings settings)
    {
        var (valid, _) = SettingsValidator.Normalize(settings);
        var json = JsonSerializer.Serialize(valid, JsonOptions);
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, overwrite: true);
        }
    }

    private void QuarantineCorruptFile()
    {
        try
        {
            File.Move(FilePath, FilePath + ".corrupt", overwrite: true);
        }
        catch (IOException)
        {
            // Leave it; the next save overwrites it.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
