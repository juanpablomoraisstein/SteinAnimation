using System.Runtime.InteropServices;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Platform.Native;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Platform.Windows;

/// <summary>
/// A transparent, click-through, topmost window that never takes focus. DWM thumbnails are drawn
/// into it. Its own surface is fully keyed out, so only the thumbnails are visible.
/// Must be created, used and disposed on the same thread, which must pump messages.
/// </summary>
public sealed class OverlayWindow : IDisposable
{
    private const string ClassName = "SteinAnimation.Overlay";
    private static readonly WndProc Proc = WindowProc;
    private static readonly object ClassGate = new();
    private static int _classRefCount;

    private bool _disposed;

    /// <param name="directComposition">The content comes from Direct3D instead of DWM thumbnails.</param>
    public OverlayWindow(bool directComposition = false)
    {
        RegisterClassOnce();
        Handle = CreateWindowEx(
            WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE | (directComposition ? WS_EX_NOREDIRECTIONBITMAP : 0),
            ClassName,
            "Stein Animation overlay",
            WS_POPUP,
            0, 0, 1, 1,
            IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (Handle == IntPtr.Zero)
        {
            ReleaseClass();
            throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}");
        }

        if (directComposition)
        {
            SetLayeredWindowAttributes(Handle, 0, 255, LWA_ALPHA);
            return;
        }

        // Black is keyed out: the window surface is invisible and DWM composes thumbnails on top.
        SetLayeredWindowAttributes(Handle, 0, 255, LWA_COLORKEY);
    }

    public IntPtr Handle { get; private set; }

    public RectI Bounds { get; private set; }

    public bool IsShown { get; private set; }

    /// <summary>Sets the bounds used to lay out the first frame, before the window is shown.</summary>
    public void Prepare(RectI bounds) => Bounds = bounds;

    public void Show(RectI bounds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Bounds = bounds;
        SetWindowPos(Handle, HWND_TOPMOST, bounds.Left, bounds.Top, Math.Max(1, bounds.Width), Math.Max(1, bounds.Height), SWP_NOACTIVATE | SWP_SHOWWINDOW);
        IsShown = true;
    }

    public void Hide()
    {
        if (_disposed || !IsShown)
        {
            return;
        }

        ShowWindow(Handle, SW_HIDE);
        IsShown = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (Handle != IntPtr.Zero)
        {
            DestroyWindow(Handle);
            Handle = IntPtr.Zero;
        }

        ReleaseClass();
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam) =>
        msg == WM_NCHITTEST ? new IntPtr(HTTRANSPARENT) : DefWindowProc(hwnd, msg, wParam, lParam);

    private static void RegisterClassOnce()
    {
        lock (ClassGate)
        {
            if (_classRefCount++ > 0)
            {
                return;
            }

            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                hInstance = GetModuleHandle(null),
                hbrBackground = GetStockObject(BLACK_BRUSH),
                lpszClassName = ClassName,
            };
            if (RegisterClassEx(ref wc) == 0)
            {
                var error = Marshal.GetLastWin32Error();
                const int ErrorClassAlreadyExists = 1410;
                if (error != ErrorClassAlreadyExists)
                {
                    _classRefCount--;
                    throw new InvalidOperationException($"RegisterClassEx failed: {error}");
                }
            }
        }
    }

    private static void ReleaseClass()
    {
        lock (ClassGate)
        {
            if (--_classRefCount == 0)
            {
                UnregisterClass(ClassName, GetModuleHandle(null));
            }
        }
    }
}
