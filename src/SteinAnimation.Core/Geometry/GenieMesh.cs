using SteinAnimation.Core.Animation;

namespace SteinAnimation.Core.Geometry;

/// <summary>Where the genie animation ends: a short segment on the taskbar.</summary>
/// <param name="Edge">Taskbar edge.</param>
/// <param name="Center">Center of the target segment, in screen pixels.</param>
/// <param name="Width">Length of the target segment, measured along the taskbar.</param>
public readonly record struct DockTarget(DockEdge Edge, PointD Center, double Width);

/// <summary>
/// The genie shape at one instant, in dock space (see <see cref="DockSpace"/>). The side walls follow
/// <see cref="GenieMesh.Funnel"/> from the window's sides to the dock segment.
/// </summary>
/// <param name="Top">Where the window's top edge is now; fractional, for smooth motion.</param>
/// <param name="Bottom">End of the visible part (the taskbar line swallows the rest).</param>
/// <param name="Rows">Length the whole window would cover.</param>
public readonly record struct GenieFrame(
    double Left, double Right, double DockLeft, double DockRight,
    double WindowTop, double PathLength, double Exponent, double Curve,
    double Top, double Bottom, double Rows, double Opacity);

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
/// <remarks>
/// With edge smoothing, <see cref="Destination"/> is the part every row of the band covers and
/// <see cref="FringeDestination"/> is the part any row covers. Drawing the fringe at half opacity
/// hides the stair steps between neighbouring bands.
/// </remarks>
public struct GenieStrip
{
    public RectD Source;
    public RectI Destination;
    public bool Visible;
    public RectD FringeSource;
    public RectI FringeDestination;
    public bool HasFringe;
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

    /// <summary>Opacity of the smoothing fringe relative to the strip.</summary>
    public const double FringeOpacity = 0.5;

    /// <summary>Resolution at which the funnel walls are measured when distributing strips.</summary>
    private const int Samples = 96;

    public static int ComputeStripCount(RectD sourceFrame, DockEdge edge, double stripPixels, int max = 160, int min = 16)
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
    /// Strips are not evenly spaced: they are concentrated where the walls are most slanted, so the
    /// sideways step between neighbours stays small. Unused strips are marked not visible.
    /// </summary>
    public static byte Build(RectD sourceFrame, DockTarget target, double progress, GenieShape shape, Span<GenieStrip> strips, bool smoothEdges = false)
    {
        strips.Clear();
        if (strips.Length == 0 || sourceFrame.IsEmpty)
        {
            return 0;
        }

        var p = Clamp01(double.IsNaN(progress) ? 0 : progress);
        var intensity = Clamp01(shape.Intensity);
        var edge = target.Edge;

        var src = DockSpace.ToDock(sourceFrame, edge);
        var dockCenter = DockSpace.ToDock(target.Center, edge);
        var halfTarget = Math.Max(1, target.Width) / 2;

        var top0 = src.Top;
        var dockY = Math.Max(dockCenter.Y, top0 + 1);
        var pathLength = dockY - top0;

        var curvePhase = Lerp(1.0, MinCurvePhase, intensity);
        var slideStart = curvePhase * 0.5;
        var slide = Clamp01((p - slideStart) / (1 - slideStart));
        var walls = new Walls(
            src.Left, src.Right, dockCenter.X - halfTarget, dockCenter.X + halfTarget, top0, pathLength,
            1 + 4 * Clamp01(shape.Curvature), Easing.SmoothStep(Clamp01(p / curvePhase)));

        // Whole pixels along the path keep the content sharp: rows are copied, not resampled.
        var rows = Math.Max(1, (int)Math.Round(Math.Min(src.Height, pathLength)));
        var top = (int)Math.Round(top0 + slide * pathLength);
        var bottom = Math.Min(top + rows, (int)Math.Round(dockY));
        if (bottom > top)
        {
            FillStrips(sourceFrame, src, edge, walls, top, bottom, rows, smoothEdges, strips);
        }

        if (!shape.FadeOut)
        {
            return 255;
        }

        var fade = Easing.SmoothStep(Clamp01((p - FadeStart) / (1 - FadeStart)));
        return (byte)Math.Round(255 * (1 - FadeAmount * fade));
    }

    /// <summary>The same shape as <see cref="Build"/>, for renderers that evaluate the curve per pixel.</summary>
    public static GenieFrame ComputeFrame(RectD sourceFrame, DockTarget target, double progress, GenieShape shape)
    {
        var p = Clamp01(double.IsNaN(progress) ? 0 : progress);
        var src = DockSpace.ToDock(sourceFrame, target.Edge);
        var dockCenter = DockSpace.ToDock(target.Center, target.Edge);
        var halfTarget = Math.Max(1, target.Width) / 2;
        var dockY = Math.Max(dockCenter.Y, src.Top + 1);
        var pathLength = dockY - src.Top;
        var curvePhase = Lerp(1.0, MinCurvePhase, Clamp01(shape.Intensity));
        var slideStart = curvePhase * 0.5;
        var top = src.Top + Clamp01((p - slideStart) / (1 - slideStart)) * pathLength;
        var rows = Math.Max(1, Math.Round(Math.Min(src.Height, pathLength)));
        var fade = shape.FadeOut ? Easing.SmoothStep(Clamp01((p - FadeStart) / (1 - FadeStart))) : 0;
        return new GenieFrame(
            src.Left, src.Right, dockCenter.X - halfTarget, dockCenter.X + halfTarget,
            src.Top, pathLength, 1 + 4 * Clamp01(shape.Curvature), Easing.SmoothStep(Clamp01(p / curvePhase)),
            top, Math.Min(top + rows, dockY), rows, 1 - FadeAmount * fade);
    }

    private static void FillStrips(RectD frame, RectD src, DockEdge edge, in Walls walls, int top, int bottom, int rows, bool smoothEdges, Span<GenieStrip> strips)
    {
        Span<double> cumulative = stackalloc double[Samples + 1];
        MeasureWalls(walls, top, bottom, strips.Length, cumulative);

        var y0 = top;
        var (left0, right0) = walls.At(y0);
        var sample = 0;
        for (var i = 0; i < strips.Length; i++)
        {
            var y1 = i == strips.Length - 1 ? bottom : BoundaryAt((i + 1.0) / strips.Length, cumulative, ref sample, top, bottom);
            if (y1 <= y0)
            {
                continue;
            }

            var (left1, right1) = walls.At(y1);
            var (left, right) = walls.At((y0 + y1) / 2.0);
            var v0 = (double)(y0 - top) / rows;
            var v1 = (double)(y1 - top) / rows;
            var (l, r) = RoundSpan(left, right);

            ref var strip = ref strips[i];
            strip.Visible = true;
            strip.Destination = ToScreen(l, y0, r, y1, edge);
            strip.Source = ToFraction(frame, src, edge, 0, v0, 1, v1);

            if (smoothEdges)
            {
                var (outerLeft, outerRight) = RoundSpan(Math.Min(left0, left1), Math.Max(right0, right1));
                var innerLeft = (int)Math.Round(Math.Max(left0, left1));
                var innerRight = (int)Math.Round(Math.Min(right0, right1));
                if (innerRight > innerLeft && (innerLeft > outerLeft || innerRight < outerRight))
                {
                    strip.HasFringe = true;
                    strip.FringeDestination = ToScreen(outerLeft, y0, outerRight, y1, edge);
                    strip.FringeSource = strip.Source;

                    // The core shows the same content as the unsmoothed band, cropped instead of squeezed.
                    var width = Math.Max(1, right - left);
                    strip.Destination = ToScreen(innerLeft, y0, innerRight, y1, edge);
                    strip.Source = ToFraction(frame, src, edge, Clamp01((innerLeft - left) / width), v0, Clamp01((innerRight - left) / width), v1);
                }
            }

            y0 = y1;
            (left0, right0) = (left1, right1);
        }
    }

    /// <summary>
    /// Builds the cumulative strip density along the path. Density follows the sideways movement of
    /// the walls, with a floor for straight parts and a cap of one strip per pixel row.
    /// </summary>
    private static void MeasureWalls(in Walls walls, int top, int bottom, int count, Span<double> cumulative)
    {
        Span<double> density = stackalloc double[Samples];
        var step = (double)(bottom - top) / Samples;
        var (left, right) = walls.At(top);
        var total = 0.0;
        for (var i = 0; i < Samples; i++)
        {
            var (nextLeft, nextRight) = walls.At(top + (i + 1) * step);
            density[i] = Math.Max(Math.Abs(nextLeft - left), Math.Abs(nextRight - right));
            total += density[i];
            (left, right) = (nextLeft, nextRight);
        }

        var floor = (total * 0.2 + 1) / Samples;
        total = 0;
        for (var i = 0; i < Samples; i++)
        {
            density[i] += floor;
            total += density[i];
        }

        // More than one strip per row is wasted: give the excess to the other parts.
        for (var pass = 0; pass < 2; pass++)
        {
            var cap = total * step / count;
            total = 0;
            for (var i = 0; i < Samples; i++)
            {
                density[i] = Math.Min(density[i], cap);
                total += density[i];
            }
        }

        cumulative[0] = 0;
        for (var i = 0; i < Samples; i++)
        {
            cumulative[i + 1] = cumulative[i] + density[i] / total;
        }
    }

    private static int BoundaryAt(double fraction, ReadOnlySpan<double> cumulative, ref int sample, int top, int bottom)
    {
        while (sample < Samples - 1 && cumulative[sample + 1] < fraction)
        {
            sample++;
        }

        var span = cumulative[sample + 1] - cumulative[sample];
        var inside = span > 0 ? Clamp01((fraction - cumulative[sample]) / span) : 1;
        return (int)Math.Round(top + (sample + inside) / Samples * (bottom - top));
    }

    private static (int Left, int Right) RoundSpan(double left, double right)
    {
        var l = (int)Math.Round(left);
        return (l, Math.Max(l + 1, (int)Math.Round(right)));
    }

    private static RectI ToScreen(int left, int top, int right, int bottom, DockEdge edge) =>
        DockSpace.FromDock(new RectD(left, top, right, bottom), edge).ToRectI();

    /// <summary>Converts a band given in dock-space fractions of the window to screen-space fractions.</summary>
    private static RectD ToFraction(RectD frame, RectD src, DockEdge edge, double u0, double v0, double u1, double v1)
    {
        var band = DockSpace.FromDock(
            new RectD(src.Left + u0 * src.Width, src.Top + v0 * src.Height, src.Left + u1 * src.Width, src.Top + v1 * src.Height), edge);
        return new RectD(
            Clamp01((band.Left - frame.Left) / frame.Width),
            Clamp01((band.Top - frame.Top) / frame.Height),
            Clamp01((band.Right - frame.Left) / frame.Width),
            Clamp01((band.Bottom - frame.Top) / frame.Height));
    }

    /// <summary>The two S-shaped funnel walls for one frame, in dock space.</summary>
    private readonly record struct Walls(
        double Left, double Right, double DockLeft, double DockRight, double Top, double Length, double Exponent, double Curve)
    {
        public (double Left, double Right) At(double y)
        {
            var funnel = Curve <= 0 ? 0 : Funnel((y - Top) / Length, Exponent) * Curve;
            return (Lerp(Left, DockLeft, funnel), Lerp(Right, DockRight, funnel));
        }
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
