using SteinAnimation.Core.Geometry;
using SteinAnimation.Platform.Native;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Platform.Windows;

/// <summary>
/// A set of DWM thumbnails of one source window, drawn into an overlay. Each thumbnail shows one
/// genie strip. DWM composes them on the GPU, including content of minimized windows, and never
/// exposes the pixels to this process (protected content stays protected).
/// </summary>
public sealed class ThumbnailStrips : IDisposable
{
    private readonly IntPtr[] _thumbnails;
    private readonly DWM_THUMBNAIL_PROPERTIES[] _last;
    private readonly bool[] _hasLast;
    private readonly WindowGeometry _geometry;
    private readonly double _scaleX;
    private readonly double _scaleY;
    private readonly int _fringeCount;
    private bool _disposed;

    private ThumbnailStrips(IntPtr[] thumbnails, int fringeCount, WindowGeometry geometry, SIZE sourceSize)
    {
        // Fringes come first: DWM draws thumbnails in registration order, so strips end up on top.
        _thumbnails = thumbnails;
        _fringeCount = fringeCount;
        _last = new DWM_THUMBNAIL_PROPERTIES[thumbnails.Length];
        _hasLast = new bool[thumbnails.Length];
        _geometry = geometry;
        SourceSize = (sourceSize.cx, sourceSize.cy);
        _scaleX = geometry.WindowRect.Width > 0 ? (double)sourceSize.cx / geometry.WindowRect.Width : 1;
        _scaleY = geometry.WindowRect.Height > 0 ? (double)sourceSize.cy / geometry.WindowRect.Height : 1;
    }

    /// <summary>Number of strips that can be shown.</summary>
    public int Count => _thumbnails.Length - _fringeCount;

    /// <summary>Size of the source window surface as DWM sees it.</summary>
    public (int Width, int Height) SourceSize { get; }

    /// <summary>Queries the DWM surface size of <paramref name="source"/> (works for minimized windows).</summary>
    public static (int Width, int Height)? QuerySourceSize(IntPtr overlay, IntPtr source)
    {
        if (DwmRegisterThumbnail(overlay, source, out var thumb) != 0)
        {
            return null;
        }

        try
        {
            return DwmQueryThumbnailSourceSize(thumb, out var size) == 0 && size.cx > 0 && size.cy > 0
                ? (size.cx, size.cy)
                : null;
        }
        finally
        {
            DwmUnregisterThumbnail(thumb);
        }
    }

    /// <summary>
    /// Registers <paramref name="count"/> thumbnails (twice as many with <paramref name="smoothEdges"/>),
    /// or returns null when DWM refuses.
    /// </summary>
    public static ThumbnailStrips? Create(IntPtr overlay, IntPtr source, WindowGeometry geometry, int count, bool smoothEdges = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var thumbs = new IntPtr[smoothEdges ? count * 2 : count];
        for (var i = 0; i < thumbs.Length; i++)
        {
            if (DwmRegisterThumbnail(overlay, source, out thumbs[i]) != 0)
            {
                for (var j = 0; j < i; j++)
                {
                    DwmUnregisterThumbnail(thumbs[j]);
                }

                return null;
            }
        }

        if (DwmQueryThumbnailSourceSize(thumbs[0], out var size) != 0 || size.cx <= 0 || size.cy <= 0)
        {
            size = new SIZE { cx = geometry.WindowRect.Width, cy = geometry.WindowRect.Height };
        }

        return new ThumbnailStrips(thumbs, smoothEdges ? count : 0, geometry, size);
    }

    /// <summary>Applies one animation frame. Destination rectangles are converted to overlay coordinates.</summary>
    public void Update(ReadOnlySpan<GenieStrip> strips, byte opacity, RectI overlayBounds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var fringeOpacity = (byte)Math.Round(opacity * GenieMesh.FringeOpacity);
        for (var i = 0; i < _thumbnails.Length; i++)
        {
            var isFringe = i < _fringeCount;
            var index = isFringe ? i : i - _fringeCount;
            var strip = index < strips.Length ? strips[index] : default;
            if (isFringe)
            {
                Apply(i, strip.HasFringe, strip.FringeSource, strip.FringeDestination, fringeOpacity, overlayBounds);
            }
            else
            {
                Apply(i, strip.Visible, strip.Source, strip.Destination, opacity, overlayBounds);
            }
        }
    }

    private void Apply(int i, bool visible, RectD source, RectI destination, byte opacity, RectI overlayBounds)
    {
        var props = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_RECTDESTINATION | DWM_TNP_RECTSOURCE | DWM_TNP_SOURCECLIENTAREAONLY,
            opacity = opacity,
            fSourceClientAreaOnly = 0,
        };

        if (visible && opacity > 0)
        {
            var d = destination.Offset(-overlayBounds.Left, -overlayBounds.Top);
            props.rcDestination = new RECT(d.Left, d.Top, d.Right, d.Bottom);
            props.rcSource = MapSource(source, _geometry.Frame, _geometry.WindowRect);
            props.fVisible = props.rcSource.Bottom > props.rcSource.Top && props.rcSource.Right > props.rcSource.Left ? 1 : 0;
        }

        if (!props.fVisible.Equals(1))
        {
            props.rcDestination = default;
            props.rcSource = default;
            props.fVisible = 0;
        }

        // DWM calls are the main per-frame cost; skip strips that did not change.
        if (_hasLast[i] && SameAs(_last[i], props))
        {
            return;
        }

        DwmUpdateThumbnailProperties(_thumbnails[i], ref props);
        _last[i] = props;
        _hasLast[i] = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var t in _thumbnails)
        {
            if (t != IntPtr.Zero)
            {
                DwmUnregisterThumbnail(t);
            }
        }
    }

    private static bool SameAs(in DWM_THUMBNAIL_PROPERTIES a, in DWM_THUMBNAIL_PROPERTIES b) =>
        a.fVisible == b.fVisible && a.opacity == b.opacity
        && (a.fVisible == 0 || (a.rcDestination.Equals(b.rcDestination) && a.rcSource.Equals(b.rcSource)));

    /// <summary>Maps a fraction of the visible frame to the thumbnail source coordinate space.</summary>
    private RECT MapSource(RectD fraction, RectI frame, RectI window)
    {
        double ToSrcX(double fx) => (frame.Left + fx * frame.Width - window.Left) * _scaleX;
        double ToSrcY(double fy) => (frame.Top + fy * frame.Height - window.Top) * _scaleY;
        return new RECT(
            (int)Math.Round(ToSrcX(fraction.Left)),
            (int)Math.Round(ToSrcY(fraction.Top)),
            (int)Math.Round(ToSrcX(fraction.Right)),
            (int)Math.Round(ToSrcY(fraction.Bottom)));
    }
}
