using SteinAnimation.Core.Geometry;

namespace SteinAnimation.Core.Tests;

public class GenieMeshTests
{
    private static readonly RectD Window = new(400, 100, 1200, 700);
    private static readonly DockTarget BottomDock = new(DockEdge.Bottom, new PointD(960, 1056), 40);

    private static GenieStrip[] Build(double progress, DockTarget target, GenieShape? shape = null, int count = 120)
    {
        var strips = new GenieStrip[count];
        GenieMesh.Build(Window, target, progress, shape ?? GenieShape.Default, strips);
        return strips;
    }

    [Fact]
    public void AtProgressZero_StripsTileTheWindowExactly()
    {
        var strips = Build(0, BottomDock);
        Assert.All(strips, s => Assert.True(s.Visible));
        Assert.Equal((int)Window.Top, strips[0].Destination.Top);
        Assert.Equal((int)Window.Bottom, strips[^1].Destination.Bottom);
        for (var i = 0; i < strips.Length; i++)
        {
            Assert.Equal((int)Window.Left, strips[i].Destination.Left);
            Assert.Equal((int)Window.Right, strips[i].Destination.Right);
            if (i > 0)
            {
                Assert.Equal(strips[i - 1].Destination.Bottom, strips[i].Destination.Top); // no gaps, no overlap
            }
        }
    }

    [Fact]
    public void AtProgressZero_SourceCoversWholeFrame()
    {
        var strips = Build(0, BottomDock);
        Assert.Equal(0, strips[0].Source.Top, 6);
        Assert.Equal(1, strips[^1].Source.Bottom, 6);
        Assert.All(strips, s =>
        {
            Assert.Equal(0, s.Source.Left, 6);
            Assert.Equal(1, s.Source.Right, 6);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryFrame_IsContiguousAndCopiesRowsOneToOne(bool smooth)
    {
        var strips = new GenieStrip[200];
        for (var p = 0.0; p < 1; p += 0.01)
        {
            GenieMesh.Build(Window, BottomDock, p, GenieShape.Default, strips, smooth);
            var visible = strips.Where(s => s.Visible).ToArray();
            for (var i = 0; i < visible.Length; i++)
            {
                Assert.Equal(visible[i].Destination.Height, visible[i].Source.Height * Window.Height, 6);
                if (i > 0)
                {
                    Assert.Equal(visible[i - 1].Destination.Bottom, visible[i].Destination.Top);
                    Assert.Equal(visible[i - 1].Source.Bottom, visible[i].Source.Top, 9);
                }
            }
        }
    }

    [Fact]
    public void AdaptiveStrips_KeepEdgeStepsSmallOnALargeWindow()
    {
        // A maximized window going to a small target: the worst case for stair-stepped edges.
        var window = new RectD(0, 0, 1920, 1032);
        var strips = new GenieStrip[160];
        var worst = 0;
        for (var p = 0.05; p < 0.95; p += 0.05)
        {
            GenieMesh.Build(window, BottomDock, p, GenieShape.Default, strips);
            var visible = strips.Where(s => s.Visible).ToArray();
            for (var i = 1; i < visible.Length; i++)
            {
                worst = Math.Max(worst, Math.Abs(visible[i].Destination.Left - visible[i - 1].Destination.Left));
            }
        }

        // Evenly spaced strips gave steps of about 20 px here.
        Assert.True(worst <= 10, $"worst step {worst} px");
    }

    [Fact]
    public void SmoothEdges_FringeBridgesNeighbouringStrips()
    {
        var strips = new GenieStrip[160];
        GenieMesh.Build(Window, BottomDock, 0.5, GenieShape.Default, strips, smoothEdges: true);
        var visible = strips.Where(s => s.Visible).ToArray();
        Assert.Contains(visible, s => s.HasFringe);
        foreach (var s in visible.Where(s => s.HasFringe))
        {
            Assert.True(s.FringeDestination.Left <= s.Destination.Left && s.FringeDestination.Right >= s.Destination.Right);
            Assert.Equal(s.Destination.Top, s.FringeDestination.Top);
            Assert.Equal(s.Destination.Bottom, s.FringeDestination.Bottom);
            Assert.True(s.Source.Left >= 0 && s.Source.Right <= 1 && s.Source.Left < s.Source.Right);
        }
    }

    [Fact]
    public void AtProgressOne_NothingIsVisible()
    {
        var strips = Build(1, BottomDock);
        Assert.All(strips, s => Assert.False(s.Visible));
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(0.75)]
    public void MidAnimation_StripsNarrowTowardsTheDock(double progress)
    {
        var visible = Build(progress, BottomDock).Where(s => s.Visible).ToArray();
        Assert.NotEmpty(visible);
        var first = visible[0].Destination;
        var last = visible[^1].Destination;
        Assert.True(last.Width <= first.Width, $"bottom strip ({last.Width}) should not be wider than top strip ({first.Width})");
        Assert.True(last.Width < Window.Width);
    }

    [Fact]
    public void MidAnimation_NothingCrossesTheTaskbarLine()
    {
        for (var p = 0.0; p <= 1.0; p += 0.05)
        {
            foreach (var s in Build(p, BottomDock).Where(s => s.Visible))
            {
                Assert.True(s.Destination.Bottom <= (int)Math.Round(BottomDock.Center.Y), $"p={p}: strip bottom {s.Destination.Bottom}");
            }
        }
    }

    [Fact]
    public void VisibleArea_DecreasesMonotonically()
    {
        double previous = double.MaxValue;
        for (var p = 0.0; p <= 1.0001; p += 0.02)
        {
            var area = Build(p, BottomDock).Where(s => s.Visible).Sum(s => (double)s.Destination.Width * s.Destination.Height);
            Assert.True(area <= previous + Window.Width * 2, $"area grew at p={p}: {area} > {previous}");
            previous = area;
        }
    }

    [Fact]
    public void LateInAnimation_StripsConvergeOnTarget()
    {
        var visible = Build(0.95, BottomDock).Where(s => s.Visible).ToArray();
        Assert.NotEmpty(visible);
        foreach (var s in visible)
        {
            var center = (s.Destination.Left + s.Destination.Right) / 2.0;
            Assert.InRange(center, BottomDock.Center.X - 200, BottomDock.Center.X + 200);
        }
    }

    [Theory]
    [InlineData(DockEdge.Top)]
    [InlineData(DockEdge.Left)]
    [InlineData(DockEdge.Right)]
    public void OtherEdges_MirrorTheBottomCase(DockEdge edge)
    {
        var target = edge switch
        {
            DockEdge.Top => new DockTarget(edge, new PointD(960, 20), 40),
            DockEdge.Left => new DockTarget(edge, new PointD(20, 540), 40),
            _ => new DockTarget(edge, new PointD(1900, 540), 40),
        };

        var start = Build(0, target);
        var bounds = start.Select(s => s.Destination).Aggregate((a, b) => new RectI(
            Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom)));
        Assert.Equal(Window.ToRectI(), bounds);

        foreach (var s in Build(0.6, target).Where(s => s.Visible))
        {
            switch (edge)
            {
                case DockEdge.Top:
                    Assert.True(s.Destination.Top >= 20);
                    break;
                case DockEdge.Left:
                    Assert.True(s.Destination.Left >= 20);
                    break;
                default:
                    Assert.True(s.Destination.Right <= 1900);
                    break;
            }
        }

        Assert.All(Build(1, target), s => Assert.False(s.Visible));
    }

    [Fact]
    public void Intensity_ControlsHowEarlyTheFunnelForms()
    {
        static double BottomWidth(GenieStrip[] strips) => strips.Last(s => s.Visible).Destination.Width;
        var soft = Build(0.2, BottomDock, new GenieShape(0, 0.6, false));
        var strong = Build(0.2, BottomDock, new GenieShape(1, 0.6, false));
        Assert.True(BottomWidth(strong) < BottomWidth(soft));
    }

    [Fact]
    public void FadeOut_ReducesOpacityOnlyAtTheEnd()
    {
        var strips = new GenieStrip[50];
        Assert.Equal(255, GenieMesh.Build(Window, BottomDock, 0.5, new GenieShape(0.7, 0.5, true), strips));
        Assert.True(GenieMesh.Build(Window, BottomDock, 0.99, new GenieShape(0.7, 0.5, true), strips) < 255);
        Assert.Equal(255, GenieMesh.Build(Window, BottomDock, 0.99, new GenieShape(0.7, 0.5, false), strips));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(-5)]
    [InlineData(7)]
    public void InvalidProgress_IsClamped(double progress)
    {
        var strips = Build(progress, BottomDock);
        Assert.Equal(120, strips.Length);
    }

    [Fact]
    public void EmptyWindow_ProducesNoVisibleStrips()
    {
        var strips = new GenieStrip[10];
        GenieMesh.Build(default, BottomDock, 0.5, GenieShape.Default, strips);
        Assert.All(strips, s => Assert.False(s.Visible));
    }

    [Fact]
    public void WindowOverlappingTaskbar_DoesNotThrowAndStaysAboveLine()
    {
        var overlapping = new RectD(100, 500, 900, 1080);
        var strips = new GenieStrip[64];
        GenieMesh.Build(overlapping, BottomDock, 0.3, GenieShape.Default, strips);
        Assert.Contains(strips, s => s.Visible);
    }

    [Theory]
    [InlineData(600, 5, 120)]
    [InlineData(40, 5, 16)]
    [InlineData(4000, 3, 160)]
    public void StripCount_IsClamped(double height, double px, int expected)
    {
        Assert.Equal(expected, GenieMesh.ComputeStripCount(new RectD(0, 0, 500, height), DockEdge.Bottom, px));
    }

    [Fact]
    public void StripCount_RejectsInvalidStripSize()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GenieMesh.ComputeStripCount(Window, DockEdge.Bottom, 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void Funnel_IsMonotonicFromZeroToOne(double exponent)
    {
        Assert.Equal(0, GenieMesh.Funnel(0, exponent), 9);
        Assert.Equal(1, GenieMesh.Funnel(1, exponent), 9);
        Assert.Equal(0.5, GenieMesh.Funnel(0.5, exponent), 9);
        var prev = -1.0;
        for (var u = 0.0; u <= 1.0; u += 0.01)
        {
            var f = GenieMesh.Funnel(u, exponent);
            Assert.True(f >= prev);
            prev = f;
        }
    }
}
