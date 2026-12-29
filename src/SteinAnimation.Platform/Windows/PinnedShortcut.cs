using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace SteinAnimation.Platform.Windows;

/// <summary>
/// Repairs taskbar pins of this application. Windows pins a copy of the Start menu shortcut, and up to
/// version 1.3.2 that shortcut took its icon from a folder that the next update deletes, which left a
/// blank page on the taskbar.
/// </summary>
public static class PinnedShortcut
{
    /// <summary>The current user's taskbar pins.</summary>
    public static string TaskbarFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    /// <summary>
    /// Points shortcuts to <paramref name="program"/> whose icon file no longer exists to the icon inside
    /// the program. Other shortcuts, and icons that work, are left alone.
    /// </summary>
    /// <returns>How many shortcuts were repaired.</returns>
    public static int RepairIcons(string folder, string program)
    {
        ArgumentException.ThrowIfNullOrEmpty(program);
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var repaired = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*.lnk"))
        {
            if (Repair(file, program))
            {
                repaired++;
                var path = Marshal.StringToHGlobalUni(file);
                SHChangeNotify(UpdateItem, PathAndFlush, path, IntPtr.Zero);
                Marshal.FreeHGlobal(path);
            }
        }

        return repaired;
    }

    private static bool Repair(string file, string program)
    {
        var link = (IShellLink)new ShellLink();
        try
        {
            var stored = (IPersistFile)link;
            stored.Load(file, ReadWrite);
            var target = new StringBuilder(1024);
            var icon = new StringBuilder(1024);
            if (link.GetPath(target, target.Capacity, IntPtr.Zero, 0) != 0
                || !string.Equals(target.ToString(), program, StringComparison.OrdinalIgnoreCase)
                || link.GetIconLocation(icon, icon.Capacity, out _) != 0
                || icon.Length == 0
                || File.Exists(Environment.ExpandEnvironmentVariables(icon.ToString()))
                || link.SetIconLocation(program, 0) != 0)
            {
                return false;
            }

            stored.Save(file, true);
            return true;
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        {
            return false; // Only cosmetic: never get in the way of the application.
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    private const int ReadWrite = 2; // STGM_READWRITE
    private const int UpdateItem = 0x2000; // SHCNE_UPDATEITEM
    private const uint PathAndFlush = 0x1005; // SHCNF_PATHW | SHCNF_FLUSH

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int change, uint flags, IntPtr item1, IntPtr item2);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        [PreserveSig]
        int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr findData, uint flags);

        void GetIDList(out IntPtr list);

        void SetIDList(IntPtr list);

        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);

        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int size);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);

        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);

        void GetHotkey(out short hotkey);

        void SetHotkey(short hotkey);

        void GetShowCmd(out int command);

        void SetShowCmd(int command);

        [PreserveSig]
        int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);

        [PreserveSig]
        int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
    }
}
