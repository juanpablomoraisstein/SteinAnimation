using SteinAnimation.Platform.Windows;

namespace SteinAnimation.Engine;

/// <summary>
/// Last known on-screen geometry of top-level windows. When the minimize event arrives the window
/// is already off-screen, so the geometry must be captured beforehand.
/// </summary>
internal sealed class WindowStateCache
{
    private const int PruneThreshold = 512;
    private readonly Dictionary<IntPtr, WindowGeometry> _entries = [];

    public int Count => _entries.Count;

    public void Update(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (WindowInspector.GetLiveGeometry(hwnd) is { } geometry)
        {
            Set(hwnd, geometry);
        }
    }

    public void Set(IntPtr hwnd, WindowGeometry geometry)
    {
        if (_entries.Count >= PruneThreshold && !_entries.ContainsKey(hwnd))
        {
            Prune();
        }

        _entries[hwnd] = geometry;
    }

    public bool TryGet(IntPtr hwnd, out WindowGeometry geometry) => _entries.TryGetValue(hwnd, out geometry);

    public void Remove(IntPtr hwnd) => _entries.Remove(hwnd);

    private void Prune()
    {
        foreach (var hwnd in _entries.Keys.ToList())
        {
            if (!SteinAnimation.Platform.Native.NativeMethods.IsWindow(hwnd))
            {
                _entries.Remove(hwnd);
            }
        }

        if (_entries.Count >= PruneThreshold)
        {
            _entries.Clear();
        }
    }
}
