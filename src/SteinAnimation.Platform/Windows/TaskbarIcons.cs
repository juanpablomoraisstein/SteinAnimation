using System.Windows.Automation;
using SteinAnimation.Core.Geometry;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Platform.Windows;

/// <summary>An icon button of a taskbar.</summary>
/// <param name="Bounds">Relative to the taskbar, in pixels.</param>
/// <param name="AppId">Application user model id, <see cref="TaskbarIcons.StartButton"/>, or null for other system buttons.</param>
public readonly record struct TaskbarButton(RectI Bounds, string? AppId);

/// <summary>
/// Finds the taskbar and its icon buttons. Read-only: positions come from UI Automation, the public
/// accessibility API, and nothing is injected into or changed in Explorer.
/// </summary>
public static class TaskbarIcons
{
    /// <summary>Stands for an application id on the Start button.</summary>
    public const string StartButton = "StartButton";

    private const string AppIdPrefix = "Appid: ";

    private static readonly Condition IconButtons = new OrCondition(
        new PropertyCondition(AutomationElement.ClassNameProperty, "Taskbar.TaskListButtonAutomationPeer"),
        new PropertyCondition(AutomationElement.AutomationIdProperty, "StartButton"),
        new PropertyCondition(AutomationElement.AutomationIdProperty, "SearchButton"),
        new PropertyCondition(AutomationElement.AutomationIdProperty, "TaskViewButton"));

    /// <summary>
    /// Handle of the taskbar that is actually visible at a point, or zero. A taskbar covered by a
    /// full-screen app is not reported. Click-through overlays are ignored by Windows here.
    /// </summary>
    public static IntPtr TaskbarAt(PointI point)
    {
        var hwnd = WindowFromPoint(new Native.POINT { X = point.X, Y = point.Y });
        if (hwnd == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var root = GetAncestor(hwnd, GA_ROOT);
        return WindowInspector.GetClassName(root) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ? root : IntPtr.Zero;
    }

    public static PointI? CursorPosition() => GetCursorPos(out var p) ? new PointI(p.X, p.Y) : null;

    public static bool IsMouseButtonDown() => GetAsyncKeyState(VK_LBUTTON) < 0;

    public static RectI? GetBounds(IntPtr taskbar) =>
        GetWindowRect(taskbar, out var r) && IsWindowVisible(taskbar) ? new RectI(r.Left, r.Top, r.Right, r.Bottom) : null;

    /// <summary>
    /// Icon buttons relative to the taskbar's top-left corner, in physical pixels, left to right.
    /// Takes tens of milliseconds: call it from a background thread. Returns an empty list when the
    /// taskbar cannot be read or is not horizontal.
    /// </summary>
    public static IReadOnlyList<TaskbarButton> Locate(IntPtr taskbar)
    {
        var previous = SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        try
        {
            if (GetBounds(taskbar) is not { } bar || bar.Width <= bar.Height)
            {
                return [];
            }

            var request = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
            request.Add(AutomationElement.BoundingRectangleProperty);
            request.Add(AutomationElement.IsOffscreenProperty);
            request.Add(AutomationElement.AutomationIdProperty);

            // The root is looked up first: inside the request it would come back without a live reference.
            var root = AutomationElement.FromHandle(taskbar);
            AutomationElementCollection found;
            using (request.Activate())
            {
                found = root.FindAll(TreeScope.Descendants, IconButtons);
            }

            var result = new List<TaskbarButton>(found.Count);
            foreach (AutomationElement element in found)
            {
                var r = element.Cached.BoundingRectangle;

                // Buttons with text labels (or the wide search box) are not plain icons.
                if (r.IsEmpty || element.Cached.IsOffscreen || r.Height < 16 || r.Width > r.Height * 1.5)
                {
                    continue;
                }

                var id = element.Cached.AutomationId;
                result.Add(new TaskbarButton(
                    new RectD(r.Left, r.Top, r.Right, r.Bottom).ToRectI().Offset(-bar.Left, -bar.Top),
                    id.StartsWith(AppIdPrefix, StringComparison.Ordinal) ? id[AppIdPrefix.Length..] : id == StartButton ? id : null));
            }

            result.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));
            return result;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException
            or System.Runtime.InteropServices.COMException or TimeoutException)
        {
            return []; // Explorer is restarting or busy; the caller tries again later.
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
        }
    }
}
