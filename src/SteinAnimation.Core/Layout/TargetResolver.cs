using SteinAnimation.Core.Geometry;

namespace SteinAnimation.Core.Layout;

public sealed record ResolvedTarget(DockTarget Target, MonitorInfo? Monitor, TaskbarInfo? Taskbar);

/// <summary>Computes where on screen a window should be "sucked" into.</summary>
public static class TargetResolver
{
    /// <summary>Below this visible thickness the taskbar is considered auto-hidden.</summary>
    private const int HiddenThreshold = 6;
    private const double LogicalIconSize = 48;

    public static ResolvedTarget Resolve(ScreenLayout layout, RectD windowFrame, PointD cursor, TargetMode mode)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var monitor = layout.MonitorFor(windowFrame);
        var clicked = layout.Taskbars.FirstOrDefault(t => t.Bounds.ToRectD().Contains(cursor));

        TaskbarInfo? taskbar;
        if (clicked is not null && mode is TargetMode.Auto or TargetMode.MouseCursor)
        {
            taskbar = clicked;
        }
        else
        {
            taskbar = (monitor is null ? null : TaskbarOn(layout, monitor))
                ?? layout.Taskbars.FirstOrDefault(t => t.IsPrimary)
                ?? layout.Taskbars.FirstOrDefault();
        }

        if (taskbar is null)
        {
            return new ResolvedTarget(FallbackTarget(monitor, windowFrame), monitor, null);
        }

        var tbMonitor = layout.MonitorFor(taskbar.Bounds.ToRectD()) ?? monitor;
        var monitorBounds = tbMonitor?.Bounds.ToRectD() ?? taskbar.Bounds.ToRectD();
        var edge = DetermineEdge(taskbar.Bounds.ToRectD(), monitorBounds);
        var visible = taskbar.Bounds.ToRectD().Intersect(monitorBounds);
        if (visible.IsEmpty)
        {
            visible = taskbar.Bounds.ToRectD();
        }

        var horizontal = edge is DockEdge.Bottom or DockEdge.Top;
        var thickness = horizontal ? visible.Height : visible.Width;
        var scale = tbMonitor?.Scale ?? 1.0;

        // Depth: the taskbar's center line, or just inside the screen edge when it is auto-hidden.
        double depth;
        if (thickness < HiddenThreshold)
        {
            depth = edge switch
            {
                DockEdge.Bottom => monitorBounds.Bottom - 1,
                DockEdge.Top => monitorBounds.Top,
                DockEdge.Left => monitorBounds.Left,
                _ => monitorBounds.Right - 1,
            };
            thickness = LogicalIconSize * scale;
        }
        else
        {
            depth = horizontal ? visible.Center.Y : visible.Center.X;
        }

        var start = horizontal ? visible.Left : visible.Top;
        var end = horizontal ? visible.Right : visible.Bottom;
        var cursorAlong = horizontal ? cursor.X : cursor.Y;
        var cursorOnThisTaskbar = ReferenceEquals(clicked, taskbar);

        var along = mode switch
        {
            TargetMode.TaskbarCenter => (start + end) / 2,
            TargetMode.TaskbarStart => start + thickness * 1.5,
            TargetMode.MouseCursor => cursorAlong,
            _ when cursorOnThisTaskbar => cursorAlong,
            _ => layout.Alignment == TaskbarAlignment.Start ? start + thickness * 1.5 : (start + end) / 2,
        };
        along = Math.Clamp(along, start, Math.Max(start, end - 1));

        var width = Math.Clamp(thickness * 0.7, 16 * scale, 96 * scale);
        var center = horizontal ? new PointD(along, depth) : new PointD(depth, along);
        return new ResolvedTarget(new DockTarget(edge, center, width), tbMonitor, taskbar);
    }

    /// <summary>Which monitor edge a taskbar is attached to.</summary>
    public static DockEdge DetermineEdge(RectD taskbar, RectD monitor)
    {
        var c = taskbar.Center;
        if (taskbar.Width >= taskbar.Height)
        {
            return c.Y < monitor.Center.Y ? DockEdge.Top : DockEdge.Bottom;
        }

        return c.X < monitor.Center.X ? DockEdge.Left : DockEdge.Right;
    }

    private static TaskbarInfo? TaskbarOn(ScreenLayout layout, MonitorInfo monitor) =>
        layout.Taskbars
            .Where(t => !monitor.Bounds.ToRectD().Intersect(t.Bounds.ToRectD()).IsEmpty)
            .OrderByDescending(t => monitor.Bounds.ToRectD().Intersect(t.Bounds.ToRectD()).Area)
            .FirstOrDefault();

    private static DockTarget FallbackTarget(MonitorInfo? monitor, RectD windowFrame)
    {
        var bounds = monitor?.Bounds.ToRectD() ?? windowFrame;
        var scale = monitor?.Scale ?? 1.0;
        return new DockTarget(DockEdge.Bottom, new PointD(bounds.Center.X, bounds.Bottom - 1), LogicalIconSize * scale * 0.7);
    }
}
