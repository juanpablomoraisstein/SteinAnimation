using SteinAnimation.Core.Geometry;

namespace SteinAnimation.Core.Layout;

/// <summary>A display monitor, in physical pixels.</summary>
/// <param name="Id">Stable device name, e.g. \\.\DISPLAY1.</param>
public sealed record MonitorInfo(string Id, RectI Bounds, RectI WorkArea, int Dpi, bool IsPrimary)
{
    public double Scale => Dpi <= 0 ? 1.0 : Dpi / 96.0;
}

/// <summary>A taskbar window (primary or secondary), in physical pixels.</summary>
public sealed record TaskbarInfo(RectI Bounds, bool IsPrimary);

public enum TaskbarAlignment
{
    Center,
    Start,
}

/// <summary>Snapshot of the desktop geometry used to compute animation targets.</summary>
public sealed record ScreenLayout(
    IReadOnlyList<MonitorInfo> Monitors,
    IReadOnlyList<TaskbarInfo> Taskbars,
    TaskbarAlignment Alignment)
{
    public MonitorInfo? Primary => Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors.FirstOrDefault();

    /// <summary>Monitor with the largest overlap with <paramref name="rect"/>, else the nearest one.</summary>
    public MonitorInfo? MonitorFor(RectD rect)
    {
        MonitorInfo? best = null;
        double bestArea = 0;
        foreach (var m in Monitors)
        {
            var area = m.Bounds.ToRectD().Intersect(rect).Area;
            if (area > bestArea)
            {
                best = m;
                bestArea = area;
            }
        }

        if (best is not null)
        {
            return best;
        }

        var c = rect.Center;
        return Monitors
            .OrderBy(m => DistanceSquared(m.Bounds.ToRectD(), c))
            .FirstOrDefault();
    }

    public MonitorInfo? MonitorContaining(PointD point) =>
        Monitors.FirstOrDefault(m => m.Bounds.ToRectD().Contains(point));

    private static double DistanceSquared(RectD r, PointD p)
    {
        var dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        var dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        return dx * dx + dy * dy;
    }
}
