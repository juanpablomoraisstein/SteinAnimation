using System.Text.Json;
using SteinAnimation.Platform.Windows;

namespace SteinAnimation.Engine;

/// <summary>
/// Remembers temporary changes the engine makes to the system (the Windows minimize animation
/// switch and windows hidden during a restore animation), so they can be undone after a crash.
/// </summary>
public sealed class RecoveryStore
{
    private readonly object _gate = new();
    private readonly string? _path;
    private RecoveryState _state = new();
    private int _writeScheduled;

    /// <param name="path">File path, or null to keep the state in memory only (tests).</param>
    public RecoveryStore(string? path)
    {
        _path = path;
        if (_path is not null && File.Exists(_path))
        {
            try
            {
                _state = JsonSerializer.Deserialize<RecoveryState>(File.ReadAllText(_path)) ?? new RecoveryState();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                _state = new RecoveryState();
            }
        }
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteinAnimation", "recovery.json");

    public bool SystemAnimationChanged
    {
        get
        {
            lock (_gate)
            {
                return _state.SystemAnimationChanged;
            }
        }
    }

    public IReadOnlyList<HiddenWindowRecord> HiddenWindows
    {
        get
        {
            lock (_gate)
            {
                return [.. _state.HiddenWindows];
            }
        }
    }

    public void SetSystemAnimationChanged(bool changed)
    {
        lock (_gate)
        {
            _state.SystemAnimationChanged = changed;
        }

        Flush(); // Rare and important: write synchronously.
    }

    public void AddHidden(HiddenWindowRecord record)
    {
        lock (_gate)
        {
            _state.HiddenWindows.RemoveAll(r => r.Handle == record.Handle);
            _state.HiddenWindows.Add(record);
        }

        ScheduleWrite();
    }

    public void RemoveHidden(long handle)
    {
        lock (_gate)
        {
            if (_state.HiddenWindows.RemoveAll(r => r.Handle == handle) == 0)
            {
                return;
            }
        }

        ScheduleWrite();
    }

    public void ClearHidden()
    {
        lock (_gate)
        {
            _state.HiddenWindows.Clear();
        }

        Flush();
    }

    public void Flush()
    {
        if (_path is null)
        {
            return;
        }

        string json;
        lock (_gate)
        {
            json = JsonSerializer.Serialize(_state);
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Recovery data is best effort; the session-only system change still resets at sign-in.
        }
    }

    /// <summary>Coalesces frequent updates into one background write, off the animation thread.</summary>
    private void ScheduleWrite()
    {
        if (_path is null || Interlocked.Exchange(ref _writeScheduled, 1) == 1)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            Interlocked.Exchange(ref _writeScheduled, 0);
            Flush();
        });
    }

    private sealed class RecoveryState
    {
        public bool SystemAnimationChanged { get; set; }
        public List<HiddenWindowRecord> HiddenWindows { get; set; } = [];
    }
}
