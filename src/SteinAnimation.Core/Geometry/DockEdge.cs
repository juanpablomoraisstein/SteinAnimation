namespace SteinAnimation.Core.Geometry;

/// <summary>The screen edge where the taskbar (the animation target) is docked.</summary>
public enum DockEdge
{
    Bottom,
    Top,
    Left,
    Right,
}

/// <summary>
/// Maps screen coordinates into "dock space", a frame in which the dock is always below the window
/// (motion towards the dock is +Y). This lets the genie math be written once for every taskbar edge.
/// All mappings are axis swaps and sign flips, so integers map to integers exactly.
/// </summary>
public static class DockSpace
{
    public static PointD ToDock(PointD p, DockEdge edge) => edge switch
    {
        DockEdge.Bottom => p,
        DockEdge.Top => new PointD(p.X, -p.Y),
        DockEdge.Right => new PointD(p.Y, p.X),
        DockEdge.Left => new PointD(p.Y, -p.X),
        _ => throw new ArgumentOutOfRangeException(nameof(edge)),
    };

    public static PointD FromDock(PointD p, DockEdge edge) => edge switch
    {
        DockEdge.Bottom => p,
        DockEdge.Top => new PointD(p.X, -p.Y),
        DockEdge.Right => new PointD(p.Y, p.X),
        DockEdge.Left => new PointD(-p.Y, p.X),
        _ => throw new ArgumentOutOfRangeException(nameof(edge)),
    };

    public static RectD ToDock(RectD r, DockEdge edge) =>
        RectD.FromCorners(ToDock(new PointD(r.Left, r.Top), edge), ToDock(new PointD(r.Right, r.Bottom), edge));

    public static RectD FromDock(RectD r, DockEdge edge) =>
        RectD.FromCorners(FromDock(new PointD(r.Left, r.Top), edge), FromDock(new PointD(r.Right, r.Bottom), edge));
}
