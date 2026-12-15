using SteinAnimation.Core.Geometry;

namespace SteinAnimation.Core.Dock;

/// <summary>
/// Redraws the Start button's four squares in high resolution. Start is not an application, so it has
/// no icon to ask for; its colors are read from the taskbar itself.
/// </summary>
public static class StartLogo
{
    private const int Size = 128;

    // Of the 24 px icon area: two 11 px squares with a 1 px gap.
    private const double Square = 11 / 24.0;
    private const double Second = 12 / 24.0;
    private const double End = 23 / 24.0;
    private const double Corner = 1 / 24.0;

    /// <param name="bar">BGRA pixels of the taskbar, top row first.</param>
    /// <param name="icon">The icon area of the Start button.</param>
    /// <returns>The logo, or null when the button is not showing the blue squares.</returns>
    public static IconArt? Create(ReadOnlySpan<byte> bar, int barWidth, int barHeight, RectI icon)
    {
        if (icon.Width < 16 || icon.Left < 0 || icon.Top < 0 || icon.Right > barWidth || icon.Bottom > barHeight)
        {
            return null;
        }

        Span<double> corners = stackalloc double[12];
        for (var i = 0; i < 4; i++)
        {
            var x = icon.Left + (int)(icon.Width * (i % 2 == 0 ? 0.25 : 0.75));
            var y = icon.Top + (int)(icon.Height * (i < 2 ? 0.25 : 0.75));
            var at = (y * barWidth + x) * 4;
            if (bar[at] - bar[at + 2] < 60)
            {
                return null;
            }

            for (var c = 0; c < 3; c++)
            {
                corners[i * 3 + c] = bar[at + c];
            }
        }

        var pixels = new byte[Size * Size * 4];
        for (var py = 0; py < Size; py++)
        {
            for (var px = 0; px < Size; px++)
            {
                double u = (px + 0.5) / Size, v = (py + 0.5) / Size;
                var coverage = Coverage(u, v);
                var at = (py * Size + px) * 4;
                for (var c = 0; c < 3; c++)
                {
                    double tx = (u - 0.25) * 2, ty = (v - 0.25) * 2;
                    var top = corners[c] + (corners[3 + c] - corners[c]) * tx;
                    var bottom = corners[6 + c] + (corners[9 + c] - corners[6 + c]) * tx;
                    pixels[at + c] = (byte)(Math.Clamp(top + (bottom - top) * ty, 0, 255) * coverage);
                }

                pixels[at + 3] = (byte)(255 * coverage);
            }
        }

        return new IconArt(Size, pixels);
    }

    private static double Coverage(double u, double v)
    {
        const double Pixel = 1.0 / Size;
        static double Axis(double t) => Math.Max(
            Math.Min(t, Square - t),
            Math.Min(t - Second, End - t));
        var edges = Math.Min(Axis(u), Axis(v));

        // Only the outer corners of the logo are rounded.
        var dx = Corner - Math.Min(u, End - u);
        var dy = Corner - Math.Min(v, End - v);
        if (dx > 0 && dy > 0)
        {
            edges = Math.Min(edges, Corner - Math.Sqrt(dx * dx + dy * dy));
        }

        return Math.Clamp(edges / Pixel + 0.5, 0, 1);
    }
}
