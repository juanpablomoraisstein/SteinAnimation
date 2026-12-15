using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SteinAnimation.Core.Dock;

namespace SteinAnimation.Platform.Windows;

/// <summary>
/// High-resolution icons of applications, by the application id of their taskbar button. Loaded in the
/// background through the public shell API and kept in memory.
/// </summary>
public sealed class AppIcons
{
    private const int Size = 128;
    private const int IconOnly = 0x4; // SIIGBF_ICONONLY
    private static readonly PropertyKey AppIdKey = new() { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };

    private readonly ConcurrentDictionary<string, Task<IconArt?>> _icons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True once the answer for this application is known.</summary>
    public bool TryGet(string appId, out IconArt? icon)
    {
        var task = _icons.GetOrAdd(appId, static id => Task.Run(() => Load(id)));
        icon = task.IsCompletedSuccessfully ? task.Result : null;
        return task.IsCompleted;
    }

    /// <summary>Forgets icons that were not found, for example because the app was not running yet.</summary>
    public void RetryMissing()
    {
        foreach (var (id, task) in _icons)
        {
            if (task.IsFaulted || (task.IsCompletedSuccessfully && task.Result is null))
            {
                _icons.TryRemove(id, out _);
            }
        }
    }

    public static IconArt? Load(string appId)
    {
        ArgumentException.ThrowIfNullOrEmpty(appId);
        return FromShell(@"shell:AppsFolder\" + appId)
            ?? (FindPinnedShortcut(appId) is { } shortcut ? FromShell(shortcut) : null)
            ?? (FindProgram(appId) is { } program ? FromShell(program) : null);
    }

    private static IconArt? FromShell(string name)
    {
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(name, IntPtr.Zero, ref id, out var factory) != 0)
        {
            return null;
        }

        try
        {
            if (factory.GetImage(new Native.SIZE { cx = Size, cy = Size }, IconOnly, out var bitmap) != 0)
            {
                return null;
            }

            try
            {
                return Read(bitmap);
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    private static IconArt? Read(IntPtr bitmap)
    {
        var info = new BitmapInfo { Size = 40, Width = Size, Height = -Size, Planes = 1, BitCount = 32 };
        var pixels = new byte[Size * Size * 4];
        var dc = CreateCompatibleDC(IntPtr.Zero);
        var rows = GetDIBits(dc, bitmap, 0, Size, pixels, ref info, 0);
        DeleteDC(dc);
        if (rows != Size)
        {
            return null;
        }

        bool visible = false, straight = false;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var a = pixels[i + 3];
            visible |= a != 0;
            straight |= pixels[i] > a || pixels[i + 1] > a || pixels[i + 2] > a;
        }

        if (!visible)
        {
            return null;
        }

        for (var i = 0; straight && i < pixels.Length; i += 4)
        {
            var a = pixels[i + 3];
            for (var c = 0; c < 3; c++)
            {
                pixels[i + c] = (byte)((pixels[i + c] * a + 127) / 255);
            }
        }

        return new IconArt(Size, pixels);
    }

    /// <summary>Some apps are pinned under an id that only their shortcut knows.</summary>
    private static string? FindPinnedShortcut(string appId)
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        if (!Directory.Exists(folder))
        {
            return null;
        }

        var id = typeof(IPropertyStore).GUID;
        foreach (var file in Directory.EnumerateFiles(folder, "*.lnk"))
        {
            if (SHGetPropertyStoreFromParsingName(file, IntPtr.Zero, 0, ref id, out var store) == 0 && HasAppId(store, appId))
            {
                return file;
            }
        }

        return null;
    }

    /// <summary>The program behind a running window with this id, or the id itself when it is a path.</summary>
    private static string? FindProgram(string appId)
    {
        if (Path.IsPathFullyQualified(appId) && File.Exists(appId))
        {
            return appId;
        }

        if (appId.StartsWith('{') && appId.IndexOf('}') is > 0 and var end && Guid.TryParse(appId[..(end + 1)], out var folder)
            && SHGetKnownFolderPath(ref folder, 0, IntPtr.Zero, out var root) == 0)
        {
            var path = Path.Join(Marshal.PtrToStringUni(root), appId[(end + 1)..]);
            Marshal.FreeCoTaskMem(root);
            return File.Exists(path) ? path : null;
        }

        string? program = null;
        var storeId = typeof(IPropertyStore).GUID;
        EnumWindows(
            (hwnd, _) =>
            {
                if (IsWindowVisible(hwnd) && SHGetPropertyStoreForWindow(hwnd, ref storeId, out var store) == 0 && HasAppId(store, appId))
                {
                    program = ProgramOf(hwnd);
                }

                return program is null;
            },
            IntPtr.Zero);
        return program;
    }

    private static string? ProgramOf(IntPtr hwnd)
    {
        _ = GetWindowThreadProcessId(hwnd, out var pid);
        var process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == IntPtr.Zero)
        {
            return null;
        }

        var buffer = new char[1024];
        var length = (uint)buffer.Length;
        var found = QueryFullProcessImageName(process, 0, buffer, ref length);
        CloseHandle(process);
        return found ? new string(buffer, 0, (int)length) : null;
    }

    private static bool HasAppId(IPropertyStore store, string appId)
    {
        try
        {
            var key = AppIdKey;
            if (store.GetValue(ref key, out var value) != 0)
            {
                return false;
            }

            const ushort VtLpwstr = 31;
            var matches = value.Type == VtLpwstr
                && string.Equals(Marshal.PtrToStringUni(value.Pointer), appId, StringComparison.OrdinalIgnoreCase);
            _ = PropVariantClear(ref value);
            return matches;
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(Native.SIZE size, int flags, out IntPtr bitmap);
    }

    [ComImport]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int GetAt(uint index, out PropertyKey key);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant value);
    }

    private delegate bool WindowCallback(IntPtr hwnd, IntPtr parameter);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string name, IntPtr context, ref Guid id, out IShellItemImageFactory item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string name, IntPtr context, int flags, ref Guid id, out IPropertyStore store);

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid id, out IPropertyStore store);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, IntPtr token, out IntPtr path);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref uint size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr item);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, [Out] byte[] bits, ref BitmapInfo info, uint usage);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public IntPtr Pointer, Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant, FirstColor;
    }
}
