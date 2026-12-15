using SteinAnimation.Platform.Native;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Platform.Windows;

/// <summary>
/// Out-of-context WinEvent hook: no DLL injection, events are posted to the installing thread,
/// which must pump messages.
/// </summary>
public sealed class WinEventHook : IDisposable
{
    public delegate void Handler(uint eventType, IntPtr hwnd, int idObject, int idChild);

    private readonly WinEventProc _proc;
    private IntPtr _hook;

    public WinEventHook(uint eventMin, uint eventMax, Handler handler, uint processId = 0)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _proc = (_, ev, hwnd, idObject, idChild, _, _) => handler(ev, hwnd, idObject, idChild);
        _hook = SetWinEventHook(eventMin, eventMax, IntPtr.Zero, _proc, processId, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero)
        {
            throw new InvalidOperationException($"SetWinEventHook failed for events 0x{eventMin:X}-0x{eventMax:X}.");
        }
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
