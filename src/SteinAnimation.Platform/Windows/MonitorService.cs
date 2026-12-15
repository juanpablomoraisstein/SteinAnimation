using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Layout;
using SteinAnimation.Platform.Native;
using Microsoft.Win32;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Platform.Windows;

/// <summary>
/// Enumerates monitors and taskbars. Call from a per-monitor-DPI-aware (v2) thread so every
/// coordinate is in physical pixels.
/// </summary>
public static class MonitorService
{
    public static ScreenLayout GetLayout() => new(GetMonitors(), GetTaskbars(), GetTaskbarAlignment());

    public static IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var result = new List<MonitorInfo>();
        MonitorEnumProc callback = (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var info = new MONITORINFOEX { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(hMonitor, ref info))
            {
                var dpi = GetDpiForMonitor(hMonitor, 0, out var dpiX, out _) == 0 ? (int)dpiX : 96;
                result.Add(new MonitorInfo(
                    info.szDevice,
                    info.rcMonitor.ToRectI(),
                    info.rcWork.ToRectI(),
                    dpi,
                    (info.dwFlags & MONITORINFOF_PRIMARY) != 0));
            }

            return true;
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return result;
    }

    public static IReadOnlyList<TaskbarInfo> GetTaskbars()
    {
        var result = new List<TaskbarInfo>();
        var primary = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
        if (primary != IntPtr.Zero && GetWindowRect(primary, out var pr))
        {
            result.Add(new TaskbarInfo(pr.ToRectI(), true));
        }

        var secondary = IntPtr.Zero;
        for (var i = 0; i < 16; i++)
        {
            secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null);
            if (secondary == IntPtr.Zero)
            {
                break;
            }

            if (IsWindowVisible(secondary) && GetWindowRect(secondary, out var sr))
            {
                result.Add(new TaskbarInfo(sr.ToRectI(), false));
            }
        }

        return result;
    }

    /// <summary>Reads the Windows 11 "Taskbar alignment" setting (centered by default).</summary>
    public static TaskbarAlignment GetTaskbarAlignment()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return key?.GetValue("TaskbarAl") is int value && value == 0 ? TaskbarAlignment.Start : TaskbarAlignment.Center;
        }
        catch (System.Security.SecurityException)
        {
            return TaskbarAlignment.Center;
        }
    }

    public static PointD GetCursorPosition() =>
        NativeMethods.GetCursorPos(out var p) ? new PointD(p.X, p.Y) : new PointD(double.NaN, double.NaN);

    public static RectI? GetWorkAreaOf(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFOEX { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info) ? info.rcWork.ToRectI() : null;
    }
}
