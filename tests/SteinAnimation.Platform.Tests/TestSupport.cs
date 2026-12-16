using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SteinAnimation.Platform.Tests;

/// <summary>Tests that need an interactive desktop with DWM (skipped in headless CI with the "Desktop" category filter).</summary>
public static class Categories
{
    public const string Desktop = "Desktop";
    public const string Performance = "Performance";
}

internal static class Win32
{
    public const int SW_MINIMIZE = 6;
    public const int SW_RESTORE = 9;

    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, IntPtr extra);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);

    /// <summary>Windows may refuse to activate a window; this keeps it above the others regardless.</summary>
    public static void KeepOnTop(IntPtr h) => SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x13);

    [DllImport("user32.dll")] public static extern IntPtr GetWindowLongPtrW(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr process, uint flags);
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int size);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    public static void UsePhysicalPixels() => SetThreadDpiAwarenessContext(new IntPtr(-4));

    public static bool IsLayered(IntPtr h) => ((long)GetWindowLongPtrW(h, -20) & 0x80000) != 0;

    public static (int Gdi, int User) GuiObjects()
    {
        var p = GetCurrentProcess();
        return ((int)GetGuiResources(p, 0), (int)GetGuiResources(p, 1));
    }
}

/// <summary>Runs SteinAnimation.TestTarget.exe: a real window in another process.</summary>
internal sealed class TestTargetProcess : IDisposable
{
    private readonly Process _process;

    public TestTargetProcess(int x = 200, int y = 150, int width = 640, int height = 420)
    {
        var exe = Locate();
        _process = Process.Start(new ProcessStartInfo(exe, $"{x} {y} {width} {height}") { UseShellExecute = false })!;
        _process.WaitForInputIdle(10_000);
        var sw = Stopwatch.StartNew();
        while (Handle == IntPtr.Zero && sw.Elapsed < TimeSpan.FromSeconds(10))
        {
            Thread.Sleep(50);
            _process.Refresh();
            Handle = _process.MainWindowHandle;
        }

        if (Handle == IntPtr.Zero)
        {
            throw new InvalidOperationException("Test target window did not appear.");
        }

        Thread.Sleep(300);
    }

    public IntPtr Handle { get; }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill();
                _process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
        }

        _process.Dispose();
    }

    private static string Locate()
    {
        // artifacts\bin\SteinAnimation.Platform.Tests\<config>\ -> artifacts\bin\SteinAnimation.TestTarget\<config>\
        var here = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var config = here.Name;
        var candidate = Path.Combine(here.Parent!.Parent!.FullName, "SteinAnimation.TestTarget", config, "SteinAnimation.TestTarget.exe");
        if (!File.Exists(candidate))
        {
            throw new FileNotFoundException("Build SteinAnimation.TestTarget first.", candidate);
        }

        return candidate;
    }
}

internal static class Screen
{
    public static Bitmap Capture(Rectangle r)
    {
        var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
        return bmp;
    }

    /// <summary>Counts pixels close to the test target's magenta band or green background.</summary>
    public static (int Magenta, int Green) CountTargetColors(Bitmap bmp)
    {
        int magenta = 0, green = 0;
        for (var y = 0; y < bmp.Height; y += 2)
        {
            for (var x = 0; x < bmp.Width; x += 2)
            {
                var c = bmp.GetPixel(x, y);
                if (c.R > 170 && c.G < 60 && c.B > 170)
                {
                    magenta++;
                }
                else if (c.R < 60 && c.G > 160 && c.B < 60)
                {
                    green++;
                }
            }
        }

        return (magenta, green);
    }

    /// <summary>Saves a capture when STEIN_DUMP_DIR is set, for manual inspection.</summary>
    public static void Dump(Bitmap bmp, string name)
    {
        var dir = Environment.GetEnvironmentVariable("STEIN_DUMP_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            return;
        }

        Directory.CreateDirectory(dir);
        bmp.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png);
    }
}
