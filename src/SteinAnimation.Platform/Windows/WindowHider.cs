using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Platform.Windows;

/// <summary>
/// Temporarily makes another application's window fully transparent while its restore animation
/// plays (DWM thumbnails still show its content). Windows offers no supported way to cloak windows
/// of other processes, so this uses WS_EX_LAYERED with alpha 0 and always reverts it.
/// </summary>
public static class WindowHider
{
    /// <summary>Returns a token that restores the window, or null if the window could not be hidden.</summary>
    public static HiddenWindow? TryHide(IntPtr hwnd)
    {
        if (!IsWindow(hwnd))
        {
            return null;
        }

        var ex = (uint)(long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((ex & WS_EX_LAYERED) != 0)
        {
            return null; // Already layered: its own alpha/color key would be lost.
        }

        System.Runtime.InteropServices.Marshal.SetLastPInvokeError(0);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_LAYERED));
        var after = (uint)(long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((after & WS_EX_LAYERED) == 0)
        {
            return null; // Blocked, e.g. by UIPI for elevated windows.
        }

        if (!SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA))
        {
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(after & ~WS_EX_LAYERED));
            return null;
        }

        return new HiddenWindow(hwnd);
    }

    /// <summary>
    /// Restores a window hidden by a previous (crashed) run. Only acts when the window is still
    /// layered; harmless otherwise.
    /// </summary>
    public static void ForceShow(IntPtr hwnd)
    {
        if (!IsWindow(hwnd))
        {
            return;
        }

        var ex = (uint)(long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((ex & WS_EX_LAYERED) == 0)
        {
            return;
        }

        SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex & ~WS_EX_LAYERED));
    }
}

public sealed class HiddenWindow : IDisposable
{
    private bool _restored;

    internal HiddenWindow(IntPtr hwnd) => Handle = hwnd;

    public IntPtr Handle { get; }

    public void Dispose()
    {
        if (_restored)
        {
            return;
        }

        _restored = true;
        WindowHider.ForceShow(Handle);
    }
}

/// <summary>Identifies a window hidden by <see cref="WindowHider"/> across process restarts.</summary>
public sealed record HiddenWindowRecord(long Handle, int ProcessId, string ClassName)
{
    public static HiddenWindowRecord From(IntPtr hwnd)
    {
        SteinAnimation.Platform.Native.NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return new HiddenWindowRecord(hwnd.ToInt64(), (int)pid, WindowInspector.GetClassName(hwnd));
    }

    /// <summary>
    /// Shows the window again only if it is still the same window (same process and class) and is
    /// still fully transparent, so an unrelated window that reused the handle is never touched.
    /// </summary>
    public bool TryRecover()
    {
        var hwnd = new IntPtr(Handle);
        if (!SteinAnimation.Platform.Native.NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        SteinAnimation.Platform.Native.NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if ((int)pid != ProcessId || WindowInspector.GetClassName(hwnd) != ClassName)
        {
            return false;
        }

        if (!SteinAnimation.Platform.Native.NativeMethods.GetLayeredWindowAttributes(hwnd, out _, out var alpha, out var flags)
            || (flags & SteinAnimation.Platform.Native.NativeMethods.LWA_ALPHA) == 0 || alpha != 0)
        {
            return false;
        }

        WindowHider.ForceShow(hwnd);
        return true;
    }
}
