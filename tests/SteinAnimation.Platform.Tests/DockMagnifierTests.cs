using System.Diagnostics;
using System.Drawing;
using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Settings;
using SteinAnimation.Engine;
using SteinAnimation.Platform.Windows;
using Xunit.Abstractions;

namespace SteinAnimation.Platform.Tests;

/// <summary>Runs the magnifier on the real taskbars, with a simulated cursor (the mouse is not moved).</summary>
[Trait("Category", Categories.Desktop)]
public sealed class DockMagnifierTests : IDisposable
{
    private static readonly PointI Away = new(300, 300);
    private readonly ITestOutputHelper _output;
    private readonly string _recoveryPath = Path.Combine(Path.GetTempPath(), $"stein-dock-{Guid.NewGuid():N}.json");
    private volatile PointBox _cursor = new(Away);

    public DockMagnifierTests(ITestOutputHelper output)
    {
        _output = output;
        Win32.UsePhysicalPixels();
    }

    private sealed record PointBox(PointI Point);

    public void Dispose() => File.Delete(_recoveryPath);

    private static GenieSettings Settings(bool genie = false, bool dock = true)
    {
        var s = new GenieSettings { Enabled = genie, DurationMs = 400, RespectSystemReducedMotion = false };
        s.Dock.Enabled = dock;
        return s;
    }

    private static List<(IntPtr Bar, RectI Bounds, IReadOnlyList<RectI> Icons)> Taskbars()
    {
        var result = new List<(IntPtr, RectI, IReadOnlyList<RectI>)>();
        foreach (var info in MonitorService.GetTaskbars())
        {
            var handle = TaskbarIcons.TaskbarAt(new PointI(info.Bounds.Left + 4, (info.Bounds.Top + info.Bounds.Bottom) / 2));
            if (handle != IntPtr.Zero)
            {
                result.Add((handle, TaskbarIcons.GetBounds(handle)!.Value, [.. TaskbarIcons.Locate(handle).Select(b => b.Bounds)]));
            }
        }

        return result;
    }

    private void MoveTo(RectI bar, RectI icon) =>
        _cursor = new(new PointI(bar.Left + (icon.Left + icon.Right) / 2, bar.Top + bar.Height / 2));

    private static int CountChanged(Bitmap a, Bitmap b)
    {
        var changed = 0;
        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                var (p, q) = (a.GetPixel(x, y), b.GetPixel(x, y));
                changed += Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 60 ? 1 : 0;
            }
        }

        return changed;
    }

    /// <summary>Ignores the surroundings of a light icon, where Windows highlights the button.</summary>
    private static int CountChangedInside(Bitmap still, Bitmap now)
    {
        bool IsIcon(int x, int y) => still.GetPixel(x, y) is var p && p.R + p.G + p.B > 150;
        var changed = 0;
        for (var y = 1; y < still.Height - 1; y++)
        {
            for (var x = 1; x < still.Width - 1; x++)
            {
                if (IsIcon(x, y) && IsIcon(x - 1, y) && IsIcon(x + 1, y) && IsIcon(x, y - 1) && IsIcon(x, y + 1))
                {
                    var (p, q) = (still.GetPixel(x, y), now.GetPixel(x, y));
                    changed += Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 60 ? 1 : 0;
                }
            }
        }

        return changed;
    }

    private static void WaitUntil(Func<bool> condition, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(8), $"timeout: {what}");
            Thread.Sleep(10);
        }
    }

    [Fact]
    public void Icons_AreFoundInsideEveryTaskbar()
    {
        var bars = Taskbars();
        Assert.NotEmpty(bars);
        foreach (var (_, bounds, icons) in bars)
        {
            Assert.NotEmpty(icons);
            Assert.All(icons, i => Assert.True(i.Left >= 0 && i.Right <= bounds.Width && i.Top >= 0 && i.Bottom <= bounds.Height));
            for (var i = 1; i < icons.Count; i++)
            {
                Assert.True(icons[i].Left >= icons[i - 1].Right - 2, "buttons must not overlap");
            }

            _output.WriteLine($"{bounds.Width}x{bounds.Height}: {icons.Count} icons");
        }
    }

    [Fact]
    public void AppIcons_AreLoadedInHighResolution()
    {
        var icon = AppIcons.Load("Microsoft.Windows.Explorer");
        Assert.NotNull(icon);
        Assert.Equal(128, icon.Size);
        Assert.Contains(icon.Pixels, p => p != 0);
        Assert.Null(AppIcons.Load("SteinAnimation.Tests.DoesNotExist"));
    }

    [Fact]
    public void Wave_WorksOnEveryTaskbarAndLeavesClicksToWindows()
    {
        using var dock = new DockMagnifier(null, () => _cursor.Point);
        var settings = Settings();
        dock.Start(settings);
        foreach (var (handle, bounds, icons) in Taskbars())
        {
            var index = icons.Count / 2;
            var strip = new Rectangle(bounds.Left + icons[0].Left, bounds.Top - bounds.Height, icons[^1].Right - icons[0].Left, bounds.Height * 2);
            using var before = Screen.Capture(strip);
            MoveTo(bounds, icons[index]);
            WaitUntil(() => dock.LastScales.Count == icons.Count && dock.LastScales[index] >= settings.Dock.Shape.MaxScale - 0.01, "icon grows");
            var scales = dock.LastScales;
            Assert.True(scales[index - 1] > 1 && scales[index - 1] < scales[index], "neighbour grows less");
            Assert.Equal(handle, TaskbarIcons.TaskbarAt(_cursor.Point)); // the overlay is click-through

            // The magnified icon is really on screen: pixels next to the native icon changed.
            Thread.Sleep(50);
            using var during = Screen.Capture(strip);
            if (Environment.GetEnvironmentVariable("STEIN_DUMP_DIR") is { Length: > 0 } dir)
            {
                before.Save(Path.Combine(dir, $"dock-{bounds.Width}-before.png"));
                during.Save(Path.Combine(dir, $"dock-{bounds.Width}-during.png"));
                for (var i = 0; i < icons.Count; i++)
                {
                    MoveTo(bounds, icons[i]);
                    Thread.Sleep(700);
                    using var one = Screen.Capture(strip);
                    one.Save(Path.Combine(dir, $"dock-{bounds.Width}-icon{i}.png"));
                }
            }

            Assert.True(CountChanged(before, during) > 100, "magnified icons must be visible");

            MoveTo(bounds, icons[0]);
            WaitUntil(() => dock.LastScales.Count > 0 && dock.LastScales[0] >= settings.Dock.Shape.MaxScale - 0.01, "wave follows");
        }

        _cursor = new(Away);
        WaitUntil(() => !dock.IsMagnifying, "icons shrink back");
        var frames = dock.FramesRendered;
        Thread.Sleep(300);
        Assert.Equal(frames, dock.FramesRendered); // nothing is drawn while idle
    }

    /// <summary>
    /// Windows shrinks an icon for a moment when it is clicked. The enlarged copy must stay whole:
    /// that small icon used to be mistaken for a notification counter and drawn inside the big one.
    /// </summary>
    [Fact]
    public void ClickedIcon_StaysWhole()
    {
        var (bar, bounds, _) = Taskbars()[0];
        using var target = new TestTargetProcess(260, 180, 500, 360);
        RectI button = default;
        WaitUntil(
            () =>
            {
                var now = TaskbarIcons.Locate(bar);
                button = now.FirstOrDefault(b => b.AppId?.Contains("TestTarget", StringComparison.OrdinalIgnoreCase) == true).Bounds;
                return !button.IsEmpty;
            },
            "button of the test window");
        Thread.Sleep(1500); // The button's entrance animation.
        button = TaskbarIcons.Locate(bar).First(b => b.AppId?.Contains("TestTarget", StringComparison.OrdinalIgnoreCase) == true).Bounds;

        var original = TaskbarIcons.CursorPosition()!.Value;
        using var dock = new DockMagnifier(null, TaskbarIcons.CursorPosition);
        var settings = Settings();
        dock.Start(settings);
        try
        {
            Win32.SetCursorPos(bounds.Left + (button.Left + button.Right) / 2, bounds.Top + bounds.Height / 2);
            WaitUntil(() => dock.LastScales.Count > 0 && dock.LastScales.Max() >= settings.Dock.Shape.MaxScale - 0.01, "icon grows");
            Thread.Sleep(600);

            // Without the running indicator at the bottom, which does change.
            var area = new Rectangle(bounds.Left + button.Left, bounds.Top, button.Width, bounds.Height - 10);
            using var still = Screen.Capture(area);
            var dir = Environment.GetEnvironmentVariable("STEIN_DUMP_DIR");
            if (dir is { Length: > 0 })
            {
                still.Save(Path.Combine(dir, "click-still.png"));
            }

            long longest = 0;
            for (var click = 0; click < 2; click++)
            {
                Win32.mouse_event(0x2, 0, 0, 0, IntPtr.Zero);
                var sw = Stopwatch.StartNew();
                var released = false;
                long? brokenSince = null;
                for (var i = 0; sw.ElapsedMilliseconds < 1100; i++)
                {
                    if (!released && sw.ElapsedMilliseconds > 90)
                    {
                        released = true;
                        Win32.mouse_event(0x4, 0, 0, 0, IntPtr.Zero);
                    }

                    using var frame = Screen.Capture(area);
                    var changed = CountChangedInside(still, frame);
                    if (changed >= 20)
                    {
                        brokenSince ??= sw.ElapsedMilliseconds;
                        longest = Math.Max(longest, sw.ElapsedMilliseconds - brokenSince.Value + 1);
                        _output.WriteLine($"CLICK {click} at {sw.ElapsedMilliseconds} ms: {changed} px, scale {dock.LastScales.DefaultIfEmpty().Max():0.00}");
                        if (dir is { Length: > 0 })
                        {
                            frame.Save(Path.Combine(dir, "click-worst.png"));
                        }
                    }
                    else
                    {
                        brokenSince = null;
                    }

                    Thread.Sleep(5);
                }
            }


            // Windows raises the taskbar over the icons on a click; they are back on the next frame.
            _output.WriteLine($"CLICK longest change {longest} ms");
            Assert.True(longest <= 20, $"the enlarged icon was broken for {longest} ms while clicked");
        }
        finally
        {
            Win32.SetCursorPos(original.X, original.Y);
        }
    }

    [Fact]
    public void Disabled_DoesNothingAndCanBeSwitchedWhileRunning()
    {
        using var dock = new DockMagnifier(null, () => _cursor.Point);
        dock.Start(Settings(dock: false));
        var (_, bounds, icons) = Taskbars()[0];
        MoveTo(bounds, icons[1]);
        Thread.Sleep(400);
        Assert.False(dock.IsMagnifying);

        dock.ApplySettings(Settings(dock: true));
        WaitUntil(() => dock.LastScales.Any(s => s > 1.3), "turned on");
        dock.ApplySettings(Settings(dock: false));
        WaitUntil(() => !dock.IsMagnifying, "turned off");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void GenieAndDock_WorkTogetherAndAlone(bool genieOn, bool dockOn)
    {
        var settings = Settings(genieOn, dockOn);
        var log = new ListLog();
        using var genie = new GenieEngine(log, new RecoveryStore(_recoveryPath));
        using var dock = new DockMagnifier(null, () => _cursor.Point);
        genie.Start(settings);
        dock.Start(settings);

        using var target = new TestTargetProcess(200, 150, 640, 420);
        Win32.SetForegroundWindow(target.Handle);
        Thread.Sleep(400);
        var (_, bounds, icons) = Taskbars()[0];
        MoveTo(bounds, icons[icons.Count / 2]);
        if (dockOn)
        {
            WaitUntil(() => dock.LastScales.Any(s => s > 1.3), "dock active");
        }

        var directions = new List<AnimationDirection>();
        genie.AnimationCompleted += (_, d) => { lock (directions) { directions.Add(d); } };
        Win32.ShowWindow(target.Handle, Win32.SW_MINIMIZE);
        Thread.Sleep(900);
        Assert.Equal(dockOn, dock.LastScales.Any(s => s > 1.3)); // still magnifying after the genie ran
        Win32.ShowWindow(target.Handle, Win32.SW_RESTORE);
        Thread.Sleep(900);
        lock (directions)
        {
            var stats = genie.GetStats();
            _output.WriteLine($"{stats}\n{string.Join("\n", log.Lines)}");
            Assert.Equal(genieOn ? [AnimationDirection.Minimize, AnimationDirection.Restore] : [], directions);
        }

        Assert.False(Win32.IsIconic(target.Handle));
        Assert.False(Win32.IsLayered(target.Handle));
    }

    [Fact]
    public void RepeatedHover_DoesNotLeakAndIdleCostsNothing()
    {
        using var dock = new DockMagnifier(null, () => _cursor.Point);
        dock.Start(Settings());
        var (_, bounds, icons) = Taskbars()[0];
        void Cycle()
        {
            MoveTo(bounds, icons[icons.Count / 2]);
            WaitUntil(() => dock.LastScales.Any(s => s > 1.3), "grow");
            _cursor = new(Away);
            WaitUntil(() => !dock.IsMagnifying, "shrink");
        }

        for (var i = 0; i < 3; i++)
        {
            Cycle();
        }

        var before = Win32.GuiObjects();
        for (var i = 0; i < 15; i++)
        {
            Cycle();
        }

        var after = Win32.GuiObjects();
        Assert.InRange(after.User - before.User, -20, 3);
        Assert.InRange(after.Gdi - before.Gdi, -20, 3);

        Thread.Sleep(1000);
        using var self = Process.GetCurrentProcess();
        var cpu = self.TotalProcessorTime;
        Thread.Sleep(4000);
        self.Refresh();
        var idle = (self.TotalProcessorTime - cpu).TotalMilliseconds / 4000 * 100;

        cpu = self.TotalProcessorTime;
        var frames = dock.FramesRendered;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 4000)
        {
            var x = bounds.Left + icons[0].Left + (icons[^1].Right - icons[0].Left) * (0.5 + 0.5 * Math.Sin(sw.ElapsedMilliseconds / 300.0));
            _cursor = new(new PointI((int)x, bounds.Top + bounds.Height / 2));
            Thread.Sleep(8);
        }

        self.Refresh();
        var active = (self.TotalProcessorTime - cpu).TotalMilliseconds / 4000 * 100;
        _output.WriteLine($"USER {before.User}->{after.User}, GDI {before.Gdi}->{after.Gdi}; idle CPU {idle:F2}% of one core; moving {active:F1}% of one core at {(dock.FramesRendered - frames) / 4.0:F0} fps");
        Assert.True(idle < 3, $"idle CPU {idle}%");
        Assert.True(active < 40, $"active CPU {active}%");
    }
}
