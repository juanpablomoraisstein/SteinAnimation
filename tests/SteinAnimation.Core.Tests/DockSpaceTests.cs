using SteinAnimation.Core.Geometry;

namespace SteinAnimation.Core.Tests;

public class DockSpaceTests
{
    [Theory]
    [InlineData(DockEdge.Bottom)]
    [InlineData(DockEdge.Top)]
    [InlineData(DockEdge.Left)]
    [InlineData(DockEdge.Right)]
    public void RoundTrip_IsIdentity(DockEdge edge)
    {
        var p = new PointD(123, -456);
        Assert.Equal(p, DockSpace.FromDock(DockSpace.ToDock(p, edge), edge));
        var r = new RectD(10, 20, 300, 400);
        Assert.Equal(r, DockSpace.FromDock(DockSpace.ToDock(r, edge), edge));
    }

    [Theory]
    [InlineData(DockEdge.Bottom, 0, 1000)]
    [InlineData(DockEdge.Top, 0, 0)]
    [InlineData(DockEdge.Left, 0, 500)]
    [InlineData(DockEdge.Right, 1900, 500)]
    public void DockIsAlwaysBelowTheWindowInDockSpace(DockEdge edge, double dockX, double dockY)
    {
        var window = new PointD(960, 500);
        var dock = edge is DockEdge.Bottom or DockEdge.Top ? new PointD(960, dockY) : new PointD(dockX, dockY);
        Assert.True(DockSpace.ToDock(dock, edge).Y > DockSpace.ToDock(window, edge).Y);
    }
}
