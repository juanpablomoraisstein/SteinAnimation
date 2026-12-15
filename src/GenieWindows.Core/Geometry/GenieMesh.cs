using GenieWindows.Core.Animation;

namespace GenieWindows.Core.Geometry;

/// <summary>Where the genie animation ends: a short segment on the taskbar.</summary>
/// <param name="Edge">Taskbar edge.</param>
/// <param name="Center">Center of the target segment, in screen pixels.</param>
/// <param name="Width">Length of the target segment, measured along the taskbar.</param>
public readonly record struct DockTarget(DockEdge Edge, PointD Center, double Width);

/// <summary>Shape parameters of the genie deformation.</summary>
/// <param name="Intensity">0..1. Higher values bend the window into the funnel earlier and harder.</param>
/// <param name="Curvature">0..1. Steepness of the S-shaped funnel walls.</param>
/// <param name="FadeOut">Fade the window slightly as it enters the taskbar.</param>
public readonly record struct GenieShape(double Intensity, double Curvature, bool FadeOut)
{
    public static GenieShape Default => new(0.75, 0.6, true);
}

/// <summary>
/// One band of the window, perpendicular to the motion. The part of the window described by
/// <see cref="Source"/> (fractions 0..1 of the window frame, screen orientation) is drawn into
/// <see cref="Destination"/> (screen pixels).
/// </summary>
public struct GenieStrip
{
    public RectD Source;
    public RectI Destination;
    public bool Visible;
}

/// <summary>
/// Computes the genie mesh: the window is sliced into strips perpendicular to the motion, and each
/// strip is placed along an S-shaped funnel that narrows towards the taskbar. The window keeps its
/// length along the path and is swallowed at the taskbar line, like the macOS effect.
/// </summary>
public static class GenieMesh
{
    /// <summary>Progress at which the funnel is fully formed, at maximum intensity.</summary>
    private const double MinCurvePhase = 0.3;
    private const double FadeStart = 0.8;
    private const double FadeAmount = 0.6;

    public static int ComputeStripCount(RectD sourceFrame, DockEdge edge, double stripPixels, int min = 16, int max = 160)
    {
        if (stripPixels <= 0 || double.IsNaN(stripPixels))
        {
            throw new ArgumentOutOfRangeException(nameof(stripPixels));
        }

        var length = DockSpace.ToDock(sourceFrame, edge).Height;
        var count = (int)Math.Round(length / stripPixels);
        return Math.Clamp(count, min, max);
    }

    /// <summary>
    /// Fills <paramref name="strips"/> for the given eased progress (0 = window fully visible,
    /// 1 = fully inside the taskbar) and returns the opacity (0..255) to apply to every strip.
    /// </summary>
    public static byte Build(RectD sourceFrame, DockTarget target, double progress, GenieShape shape, Span<GenieStrip> strips)
    {
        if (strips.Length == 0)
        {
            return 0;
        }

        if (sourceFrame.IsEmpty)
        {
            strips.Clear();
            return 0;
        }

        var p = Clamp01(double.IsNaN(progress) ? 0 : progress);
        var intensity = Clamp01(shape.Intensity);
        var edge = target.Edge;

        var src = DockSpace.ToDock(sourceFrame, edge);
        var dockCenter = DockSpace.ToDock(target.Center, edge);
        var halfTarget = Math.Max(1, target.Width) / 2;
        var dockLeft = dockCenter.X - halfTarget;
        var dockRight = dockCenter.X + halfTarget;

        var top0 = src.Top;
        var dockY = Math.Max(dockCenter.Y, top0 + 1);
        var dockLine = (int)Math.Round(dockY);
        var pathLength = dockY - top0;
        var rowLength = Math.Min(src.Height, pathLength);

        var curvePhase = Lerp(1.0, MinCurvePhase, intensity);
        var curve = Easing.SmoothStep(Clamp01(p / curvePhase));
        var slideStart = curvePhase * 0.5;
        var slide = Clamp01((p - slideStart) / (1 - slideStart));
        var yTop = top0 + slide * pathLength;
        var exponent = 1 + 4 * Clamp01(shape.Curvature);

        var n = strips.Length;
        var y0 = RowBoundary(0);
        for (var i = 0; i < n; i++)
        {
            var v0 = (double)i / n;
            var v1 = (double)(i + 1) / n;
            var y1 = RowBoundary(v1);
            var visibleEnd = Math.Min(y1, dockLine);
            if (visibleEnd <= y0)
            {
                strips[i] = default;
                y0 = y1;
                continue;
            }

            // Portion of this band that has not yet been swallowed by the taskbar.
            var rawY0 = yTop + v0 * rowLength;
            var rawY1 = yTop + v1 * rowLength;
            var keep = rawY1 > dockY ? Clamp01((dockY - rawY0) / (rawY1 - rawY0)) : 1.0;
            var vEnd = v0 + (v1 - v0) * keep;

            var mid = (y0 + visibleEnd) / 2.0;
            var u = Clamp01((mid - top0) / pathLength);
            var funnel = Funnel(u, exponent) * curve;
            var left = (int)Math.Round(Lerp(src.Left, dockLeft, funnel));
            var right = (int)Math.Round(Lerp(src.Right, dockRight, funnel));
            if (right <= left)
            {
                right = left + 1;
            }

            var destDock = new RectD(left, y0, right, visibleEnd);
            var srcBandDock = new RectD(src.Left, src.Top + v0 * src.Height, src.Right, src.Top + vEnd * src.Height);
            var srcBand = DockSpace.FromDock(srcBandDock, edge);

            strips[i] = new GenieStrip
            {
                Destination = DockSpace.FromDock(destDock, edge).ToRectI(),
                Source = new RectD(
                    Clamp01((srcBand.Left - sourceFrame.Left) / sourceFrame.Width),
                    Clamp01((srcBand.Top - sourceFrame.Top) / sourceFrame.Height),
                    Clamp01((srcBand.Right - sourceFrame.Left) / sourceFrame.Width),
                    Clamp01((srcBand.Bottom - sourceFrame.Top) / sourceFrame.Height)),
                Visible = true,
            };
            y0 = y1;
        }

        if (!shape.FadeOut)
        {
            return 255;
        }

        var fade = Easing.SmoothStep(Clamp01((p - FadeStart) / (1 - FadeStart)));
        return (byte)Math.Round(255 * (1 - FadeAmount * fade));

        int RowBoundary(double v) => (int)Math.Round(yTop + v * rowLength);
    }

    /// <summary>
    /// S-shaped funnel profile: 0 at the window's top edge, 1 at the taskbar.
    /// The exponent controls the steepness (1 = straight walls).
    /// </summary>
    internal static double Funnel(double u, double exponent)
    {
        u = Clamp01(u);
        var a = Math.Pow(u, exponent);
        var b = Math.Pow(1 - u, exponent);
        return a + b == 0 ? 0 : a / (a + b);
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
}
