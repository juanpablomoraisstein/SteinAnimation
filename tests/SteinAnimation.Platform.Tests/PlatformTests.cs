using SteinAnimation.Core.Geometry;
using SteinAnimation.Platform.OsServices;
using SteinAnimation.Platform.Windows;

namespace SteinAnimation.Platform.Tests;

public class MonitorServiceTests
{
    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void Layout_HasAPrimaryMonitorWithSaneGeometry()
    {
        Win32.UsePhysicalPixels();
        var layout = MonitorService.GetLayout();
        Assert.NotEmpty(layout.Monitors);
        Assert.Single(layout.Monitors, m => m.IsPrimary);
        foreach (var m in layout.Monitors)
        {
            Assert.False(m.Bounds.IsEmpty);
            Assert.InRange(m.Dpi, 72, 960);
            Assert.True(m.WorkArea.Left >= m.Bounds.Left && m.WorkArea.Right <= m.Bounds.Right);
            Assert.StartsWith(@"\\.\", m.Id, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void Taskbar_IsFoundOnThePrimaryMonitor()
    {
        Win32.UsePhysicalPixels();
        var layout = MonitorService.GetLayout();
        var primaryBar = Assert.Single(layout.Taskbars, t => t.IsPrimary);
        var primary = layout.Primary!;
        Assert.False(primary.Bounds.ToRectD().Intersect(primaryBar.Bounds.ToRectD()).IsEmpty);
    }
}

public sealed class PinnedShortcutTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("stein-pins").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void OnlyOwnShortcutsWithAMissingIcon_AreRepaired()
    {
        var program = Environment.ProcessPath!;
        var other = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        var missing = Path.Combine(_folder, "deleted", "SteinIcon");
        Create("broken", program, missing + ",0");
        Create("working", program, other + ",0");
        Create("other", other, missing + ",0");

        Assert.Equal(1, PinnedShortcut.RepairIcons(_folder, program));
        Assert.Equal(program + ",0", IconOf("broken"), ignoreCase: true);
        Assert.Equal(other + ",0", IconOf("working"), ignoreCase: true);
        Assert.Equal(missing + ",0", IconOf("other"), ignoreCase: true);
        Assert.Equal(0, PinnedShortcut.RepairIcons(_folder, program));
        Assert.Equal(0, PinnedShortcut.RepairIcons(Path.Combine(_folder, "none"), program));
    }

    private static dynamic Shell() => Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;

    private void Create(string name, string target, string icon)
    {
        var link = Shell().CreateShortcut(Path.Combine(_folder, name + ".lnk"));
        link.TargetPath = target;
        link.IconLocation = icon;
        link.Save();
    }

    private string IconOf(string name) => Shell().CreateShortcut(Path.Combine(_folder, name + ".lnk")).IconLocation;
}

public sealed class StartupRegistrationTests : IDisposable
{
    private const string TestKey = @"Software\SteinAnimationTests\Run";
    private readonly StartupRegistration _registration = new(TestKey, "SteinAnimationTest");

    public void Dispose()
    {
        _registration.Disable();
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\SteinAnimationTests", throwOnMissingSubKey: false);
    }

    [Fact]
    public void EnableDisable_RoundTrips()
    {
        const string exe = @"C:\Program Files\Stein Animation\SteinAnimation.exe";
        Assert.False(_registration.IsEnabled(exe));
        _registration.Enable(exe);
        Assert.True(_registration.IsEnabled(exe));
        Assert.True(_registration.IsRegistered());
        Assert.False(_registration.IsEnabled(@"C:\Other\SteinAnimation.exe"));
        _registration.Disable();
        Assert.False(_registration.IsRegistered());
        _registration.Disable(); // idempotent
    }

    [Fact]
    public void Command_QuotesPathAndStartsInTray()
    {
        Assert.Equal("\"C:\\a b\\x.exe\" --tray", StartupRegistration.BuildCommand(@"C:\a b\x.exe"));
        Assert.Equal("\"C:\\a b\\x.exe\"", StartupRegistration.BuildCommand(@"C:\a b\x.exe", startInTray: false));
        Assert.Throws<ArgumentException>(() => StartupRegistration.BuildCommand("C:\\\"evil\".exe"));
        Assert.ThrowsAny<ArgumentException>(() => StartupRegistration.BuildCommand(" "));
    }
}

public class OverlayWindowTests
{
    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void CreateAndDispose_DoesNotLeakUserObjects()
    {
        Win32.UsePhysicalPixels();
        using (new OverlayWindow())
        {
        }

        var before = Win32.GuiObjects();
        for (var i = 0; i < 200; i++)
        {
            using var overlay = new OverlayWindow();
            overlay.Show(new RectI(10, 10, 110, 110));
            overlay.Hide();
        }

        var after = Win32.GuiObjects();
        Assert.InRange(after.User - before.User, -5, 5);
        Assert.InRange(after.Gdi - before.Gdi, -5, 5);
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void DisposeTwice_IsSafe()
    {
        var overlay = new OverlayWindow();
        overlay.Dispose();
        overlay.Dispose();
        Assert.Throws<ObjectDisposedException>(() => overlay.Show(new RectI(0, 0, 10, 10)));
    }
}

public class SystemAnimationTests
{
    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void MinimizeAnimationSetting_CanBeToggledAndRestored()
    {
        var original = SystemAnimation.IsMinimizeAnimationEnabled();
        try
        {
            Assert.True(SystemAnimation.SetMinimizeAnimationEnabled(!original));
            Assert.Equal(!original, SystemAnimation.IsMinimizeAnimationEnabled());
        }
        finally
        {
            SystemAnimation.SetMinimizeAnimationEnabled(original);
        }

        Assert.Equal(original, SystemAnimation.IsMinimizeAnimationEnabled());
    }
}

[Collection("Desktop windows")]
public class ThumbnailAndHiderTests
{
    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void Thumbnails_ShowContentOfMinimizedWindowInOverlay()
    {
        Win32.UsePhysicalPixels();
        using var target = new TestTargetProcess(200, 150, 640, 420);
        var geometry = WindowInspector.GetLiveGeometry(target.Handle)!.Value;
        Win32.ShowWindow(target.Handle, Win32.SW_MINIMIZE);
        Thread.Sleep(400);
        Assert.True(Win32.IsIconic(target.Handle));

        using var overlay = new OverlayWindow();
        var bounds = new RectI(900, 150, 1220, 360);
        using var strips = ThumbnailStrips.Create(overlay.Handle, target.Handle, geometry, 8);
        Assert.NotNull(strips);
        var mesh = new GenieStrip[8];
        GenieMesh.Build(geometry.Frame.ToRectD(), new DockTarget(DockEdge.Bottom, new PointD(1060, 2000), 40), 0, new GenieShape(0.7, 0.5, false), mesh);

        // Draw the whole window scaled into the overlay by mapping each strip to a slice of 'bounds'.
        for (var i = 0; i < mesh.Length; i++)
        {
            var h = bounds.Height / mesh.Length;
            mesh[i].Destination = new RectI(bounds.Left, bounds.Top + i * h, bounds.Right, bounds.Top + (i + 1) * h);
        }

        strips!.Update(mesh, 255, bounds);
        overlay.Show(bounds);
        Thread.Sleep(400);

        using var shot = Screen.Capture(new System.Drawing.Rectangle(bounds.Left, bounds.Top, bounds.Width, bounds.Height));
        Screen.Dump(shot, "thumbnail-minimized");
        var (magenta, green) = Screen.CountTargetColors(shot);
        Assert.True(magenta > 100 && green > 100, $"magenta={magenta} green={green}");
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void Hider_HidesAndRestoresAnotherProcessWindow()
    {
        Win32.UsePhysicalPixels();
        using var target = new TestTargetProcess(260, 180, 500, 360);
        Win32.KeepOnTop(target.Handle);
        using (var hidden = WindowHider.TryHide(target.Handle))
        {
            Assert.NotNull(hidden);
            Assert.True(Win32.IsLayered(target.Handle));
            Thread.Sleep(300);
            using var shot = Screen.Capture(new System.Drawing.Rectangle(300, 260, 300, 150));
            Assert.Equal(0, Screen.CountTargetColors(shot).Green);
        }

        Assert.False(Win32.IsLayered(target.Handle));
        Thread.Sleep(300);
        using var after = Screen.Capture(new System.Drawing.Rectangle(300, 260, 300, 150));
        Assert.True(Screen.CountTargetColors(after).Green > 100);
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void HiddenWindowRecord_RecoversOnlyTheSameTransparentWindow()
    {
        using var target = new TestTargetProcess(260, 180, 500, 360);
        var record = HiddenWindowRecord.From(target.Handle);
        Assert.False(record.TryRecover()); // not hidden: untouched

        var hidden = WindowHider.TryHide(target.Handle);
        Assert.NotNull(hidden);
        Assert.False((record with { ClassName = "Other" }).TryRecover());
        Assert.True(Win32.IsLayered(target.Handle));
        Assert.True(record.TryRecover());
        Assert.False(Win32.IsLayered(target.Handle));
    }
}
