using SteinAnimation.Core.Geometry;

namespace SteinAnimation.Core.Dock;

/// <summary>A square picture with premultiplied BGRA pixels, top row first.</summary>
public sealed record IconArt(int Size, byte[] Pixels);

/// <summary>
/// Decides whether an application's own high-resolution icon is the one the taskbar is showing, by
/// comparing both at the size of the taskbar. A themed, framed or replaced icon does not match.
/// </summary>
public static class IconMatch
{
    /// <summary>Largest average color difference (0..1) between the two pictures of the same icon.</summary>
    public const double MaxError = 0.1;

    // Counters and status overlays sit on the right side of the icon.
    private const double ComparedWidth = 0.55;

    /// <param name="bar">BGRA pixels of the taskbar, top row first.</param>
    /// <param name="icon">Where the taskbar should be drawing the icon.</param>
    /// <returns>Where the icon really is (within one pixel), or null when it is another picture.</returns>
    public static RectI? Find(IconArt art, ReadOnlySpan<byte> bar, int barWidth, int barHeight, RectI icon)
    {
        ArgumentNullException.ThrowIfNull(art);
        if (icon.IsEmpty)
        {
            return null;
        }

        var small = Shrink(art, icon.Width, icon.Height);
        var best = MaxError;
        RectI? found = null;
        ReadOnlySpan<int> shifts = [0, -1, 1];
        foreach (var dy in shifts)
        {
            foreach (var dx in shifts)
            {
                var place = icon.Offset(dx, dy);
                if (place.Left < 0 || place.Top < 0 || place.Right > barWidth || place.Bottom > barHeight)
                {
                    continue;
                }

                var error = Compare(small, bar, barWidth, place);
                if (error < best)
                {
                    best = error;
                    found = place;
                }
            }
        }

        return found;
    }

    private static double Compare(float[] small, ReadOnlySpan<byte> bar, int barWidth, RectI place)
    {
        double sum = 0;
        var count = 0;
        var columns = (int)Math.Ceiling(place.Width * ComparedWidth);
        for (var y = 0; y < place.Height; y++)
        {
            for (var x = 0; x < columns; x++)
            {
                var s = (y * place.Width + x) * 4;
                if (small[s + 3] < 0.95f)
                {
                    continue; // The bar shows through here.
                }

                var b = ((place.Top + y) * barWidth + place.Left + x) * 4;
                sum += Math.Abs(small[s] - bar[b] / 255f) + Math.Abs(small[s + 1] - bar[b + 1] / 255f) + Math.Abs(small[s + 2] - bar[b + 2] / 255f);
                count += 3;
            }
        }

        // Too little solid area proves nothing.
        return count < place.Width * place.Height * 3 / 8 ? double.MaxValue : sum / count;
    }

    private static float[] Shrink(IconArt art, int width, int height)
    {
        var result = new float[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            int top = y * art.Size / height, bottom = Math.Max(top + 1, (y + 1) * art.Size / height);
            for (var x = 0; x < width; x++)
            {
                int left = x * art.Size / width, right = Math.Max(left + 1, (x + 1) * art.Size / width);
                var to = (y * width + x) * 4;
                for (var sy = top; sy < bottom; sy++)
                {
                    for (var sx = left; sx < right; sx++)
                    {
                        for (var c = 0; c < 4; c++)
                        {
                            result[to + c] += art.Pixels[(sy * art.Size + sx) * 4 + c];
                        }
                    }
                }

                var scale = 1f / (255 * (bottom - top) * (right - left));
                for (var c = 0; c < 4; c++)
                {
                    result[to + c] *= scale;
                }
            }
        }

        return result;
    }
}
