using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Layout;

namespace SteinAnimation.Core.Tests;

public class TargetResolverTests
{
    private static readonly MonitorInfo Primary = new(@"\\.\DISPLAY1", new RectI(0, 0, 1920, 1080), new RectI(0, 0, 1920, 1032), 96, true);
    private static readonly MonitorInfo Portrait = new(@"\\.\DISPLAY2", new RectI(-1080, -418, 0, 1502), new RectI(-1080, -418, 0, 1454), 96, false);
    private static readonly MonitorInfo HiDpi = new(@"\\.\DISPLAY3", new RectI(1920, 0, 5760, 2160), new RectI(1920, 0, 5760, 2064), 192, false);
    private static readonly TaskbarInfo PrimaryBar = new(new RectI(0, 1032, 1920, 1080), true);
    private static readonly TaskbarInfo PortraitBar = new(new RectI(-1080, 1454, 0, 1502), false);
    private static readonly TaskbarInfo HiDpiBar = new(new RectI(1920, 2064, 5760, 2160), false);
    private static readonly PointD FarCursor = new(500, 500);

    private static ScreenLayout Layout(TaskbarAlignment alignment = TaskbarAlignment.Center, params TaskbarInfo[] bars) =>
        new([Primary, Portrait, HiDpi], bars.Length == 0 ? [PrimaryBar, PortraitBar, HiDpiBar] : bars, alignment);

    [Fact]
    public void CenteredTaskbar_TargetsItsMiddle()
    {
        var r = TargetResolver.Resolve(Layout(), new RectD(200, 100, 800, 600), FarCursor, TargetMode.Auto);
        Assert.Equal(DockEdge.Bottom, r.Target.Edge);
        Assert.Equal(960, r.Target.Center.X, 1);
        Assert.Equal(1056, r.Target.Center.Y, 1);
        Assert.Same(Primary, r.Monitor);
    }

    [Fact]
    public void LeftAlignedTaskbar_TargetsTheStart()
    {
        var r = TargetResolver.Resolve(Layout(TaskbarAlignment.Start), new RectD(200, 100, 800, 600), FarCursor, TargetMode.Auto);
        Assert.True(r.Target.Center.X < 200);
    }

    [Fact]
    public void CursorOnTaskbar_TargetsTheClickedButton()
    {
        var r = TargetResolver.Resolve(Layout(), new RectD(200, 100, 800, 600), new PointD(1300, 1050), TargetMode.Auto);
        Assert.Equal(1300, r.Target.Center.X, 1);
    }

    [Fact]
    public void CursorOnAnotherMonitorsTaskbar_UsesThatTaskbar()
    {
        var r = TargetResolver.Resolve(Layout(), new RectD(200, 100, 800, 600), new PointD(-500, 1480), TargetMode.Auto);
        Assert.Same(PortraitBar, r.Taskbar);
        Assert.Equal(-500, r.Target.Center.X, 1);
    }

    [Fact]
    public void WindowOnSecondaryMonitor_UsesThatMonitorsTaskbar()
    {
        var r = TargetResolver.Resolve(Layout(), new RectD(-900, 100, -100, 900), FarCursor, TargetMode.TaskbarCenter);
        Assert.Same(PortraitBar, r.Taskbar);
        Assert.Equal(-540, r.Target.Center.X, 1);
    }

    [Fact]
    public void MonitorWithoutTaskbar_FallsBackToPrimaryTaskbar()
    {
        var r = TargetResolver.Resolve(Layout(TaskbarAlignment.Center, PrimaryBar), new RectD(-900, 100, -100, 900), FarCursor, TargetMode.Auto);
        Assert.Same(PrimaryBar, r.Taskbar);
    }

    [Fact]
    public void NoTaskbar_FallsBackToBottomOfMonitor()
    {
        var layout = new ScreenLayout([Primary], [], TaskbarAlignment.Center);
        var r = TargetResolver.Resolve(layout, new RectD(200, 100, 800, 600), FarCursor, TargetMode.Auto);
        Assert.Equal(DockEdge.Bottom, r.Target.Edge);
        Assert.Equal(1079, r.Target.Center.Y);
        Assert.Null(r.Taskbar);
    }

    [Fact]
    public void HighDpiMonitor_ScalesTargetWidth()
    {
        var low = TargetResolver.Resolve(Layout(), new RectD(200, 100, 800, 600), FarCursor, TargetMode.Auto);
        var high = TargetResolver.Resolve(Layout(), new RectD(2500, 100, 3500, 900), FarCursor, TargetMode.Auto);
        Assert.Same(HiDpiBar, high.Taskbar);
        Assert.True(high.Target.Width > low.Target.Width);
    }

    [Fact]
    public void MouseCursorMode_ProjectsCursorOntoTaskbar()
    {
        var r = TargetResolver.Resolve(Layout(), new RectD(200, 100, 800, 600), new PointD(1500, 300), TargetMode.MouseCursor);
        Assert.Equal(1500, r.Target.Center.X, 1);
        Assert.Equal(1056, r.Target.Center.Y, 1);
    }

    [Fact]
    public void AutoHiddenTaskbar_TargetsScreenEdge()
    {
        var hidden = new TaskbarInfo(new RectI(0, 1078, 1920, 1126), true);
        var r = TargetResolver.Resolve(new ScreenLayout([Primary], [hidden], TaskbarAlignment.Center), new RectD(200, 100, 800, 600), FarCursor, TargetMode.Auto);
        Assert.Equal(1079, r.Target.Center.Y);
    }

    [Theory]
    [InlineData(0, 1032, 1920, 1080, DockEdge.Bottom)]
    [InlineData(0, 0, 1920, 48, DockEdge.Top)]
    [InlineData(0, 0, 60, 1080, DockEdge.Left)]
    [InlineData(1860, 0, 1920, 1080, DockEdge.Right)]
    public void DetermineEdge_FromTaskbarRect(int l, int t, int r, int b, DockEdge expected)
    {
        Assert.Equal(expected, TargetResolver.DetermineEdge(new RectD(l, t, r, b), new RectD(0, 0, 1920, 1080)));
    }

    [Fact]
    public void VerticalTaskbar_TargetsAlongY()
    {
        var bar = new TaskbarInfo(new RectI(1860, 0, 1920, 1032), true);
        var r = TargetResolver.Resolve(new ScreenLayout([Primary], [bar], TaskbarAlignment.Center), new RectD(200, 100, 800, 600), FarCursor, TargetMode.TaskbarCenter);
        Assert.Equal(DockEdge.Right, r.Target.Edge);
        Assert.Equal(1890, r.Target.Center.X, 1);
        Assert.Equal(516, r.Target.Center.Y, 1);
    }

    [Fact]
    public void MonitorFor_PicksLargestOverlapThenNearest()
    {
        var layout = Layout();
        Assert.Same(Primary, layout.MonitorFor(new RectD(-100, 0, 900, 500)));
        Assert.Same(Portrait, layout.MonitorFor(new RectD(-1000, 0, 50, 500)));
        Assert.Same(Primary, layout.MonitorFor(new RectD(800, -400, 900, -300)));
        Assert.Equal(2.0, HiDpi.Scale);
    }
}
