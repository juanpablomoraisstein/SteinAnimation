using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Policy;
using SteinAnimation.Platform.Native;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Platform.Windows;

/// <summary>Reads facts about other applications' windows. Never modifies them.</summary>
public sealed class WindowInspector
{
    private const int MaxCachedProcesses = 256;
    private readonly Dictionary<uint, string?> _processNames = [];

    public WindowCandidate? GetCandidate(IntPtr hwnd)
    {
        if (!IsWindow(hwnd))
        {
            return null;
        }

        GetWindowThreadProcessId(hwnd, out var pid);
        var style = (uint)(long)GetWindowLongPtr(hwnd, GWL_STYLE);
        var exStyle = (uint)(long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        GetWindowDisplayAffinity(hwnd, out var affinity);
        GetWindowPlacementSize(hwnd, out var width, out var height);

        return new WindowCandidate
        {
            ClassName = GetClassName(hwnd),
            ProcessId = (int)pid,
            ProcessName = GetProcessName(pid),
            IsVisible = IsWindowVisible(hwnd),
            IsChild = (style & WS_CHILD) != 0 || GetAncestor(hwnd, GA_ROOT) != hwnd,
            IsToolWindow = (exStyle & WS_EX_TOOLWINDOW) != 0,
            IsLayered = (exStyle & WS_EX_LAYERED) != 0,
            IsCloaked = IsCloaked(hwnd),
            DisplayAffinity = affinity,
            Width = width,
            Height = height,
        };
    }

    /// <summary>Current geometry, or null when the window is minimized or hidden.</summary>
    public static WindowGeometry? GetLiveGeometry(IntPtr hwnd)
    {
        if (!IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd))
        {
            return null;
        }

        if (!GetWindowRect(hwnd, out var wr))
        {
            return null;
        }

        var frame = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT fr, 16) == 0 ? fr.ToRectI() : wr.ToRectI();
        var geometry = new WindowGeometry(frame, wr.ToRectI(), IsZoomed(hwnd));
        return geometry.IsValid ? geometry : null;
    }

    /// <summary>
    /// Best-effort geometry of a minimized window from its placement (restore rectangle).
    /// Used when no cached geometry is available. Snapped windows are not exact here.
    /// </summary>
    public static WindowGeometry? GetPlacementGeometry(IntPtr hwnd, RectI? workAreaOfPrimary, RectI? workAreaOfOwnMonitor)
    {
        var placement = new WINDOWPLACEMENT { length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref placement))
        {
            return null;
        }

        var maximized = (placement.flags & WPF_RESTORETOMAXIMIZED) != 0;
        if (maximized && workAreaOfOwnMonitor is { } work)
        {
            return new WindowGeometry(work, work, true);
        }

        // rcNormalPosition is in workspace coordinates (relative to the primary monitor's work area).
        var offsetX = workAreaOfPrimary?.Left ?? 0;
        var offsetY = workAreaOfPrimary?.Top ?? 0;
        var r = placement.rcNormalPosition.ToRectI().Offset(offsetX, offsetY);
        var geometry = new WindowGeometry(r, r, false);
        return geometry.IsValid ? geometry : null;
    }

    public static string GetClassName(IntPtr hwnd)
    {
        var buffer = new char[256];
        var length = NativeMethods.GetClassName(hwnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    public static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    public string? GetProcessName(uint pid)
    {
        if (_processNames.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        if (_processNames.Count >= MaxCachedProcesses)
        {
            _processNames.Clear();
        }

        var name = QueryProcessName(pid);
        _processNames[pid] = name;
        return name;
    }

    private static string? QueryProcessName(uint pid)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new char[1024];
            var size = (uint)buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref size)
                ? Path.GetFileName(new string(buffer, 0, (int)size))
                : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static void GetWindowPlacementSize(IntPtr hwnd, out int width, out int height)
    {
        if (GetWindowRect(hwnd, out var r) && !IsIconic(hwnd))
        {
            width = r.Right - r.Left;
            height = r.Bottom - r.Top;
            return;
        }

        var placement = new WINDOWPLACEMENT { length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (GetWindowPlacement(hwnd, ref placement))
        {
            width = placement.rcNormalPosition.Right - placement.rcNormalPosition.Left;
            height = placement.rcNormalPosition.Bottom - placement.rcNormalPosition.Top;
            return;
        }

        width = height = 0;
    }
}
