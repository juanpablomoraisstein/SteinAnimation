using GenieWindows.Core.Geometry;
using GenieWindows.Platform.Native;
using static GenieWindows.Platform.Native.NativeMethods;

namespace GenieWindows.Platform.Windows;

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
    private bool _disposed;

    private ThumbnailStrips(IntPtr[] thumbnails, WindowGeometry geometry, SIZE sourceSize)
    {
        _thumbnails = thumbnails;
        _last = new DWM_THUMBNAIL_PROPERTIES[thumbnails.Length];
        _hasLast = new bool[thumbnails.Length];
        _geometry = geometry;
        SourceSize = (sourceSize.cx, sourceSize.cy);
        _scaleX = geometry.WindowRect.Width > 0 ? (double)sourceSize.cx / geometry.WindowRect.Width : 1;
        _scaleY = geometry.WindowRect.Height > 0 ? (double)sourceSize.cy / geometry.WindowRect.Height : 1;
    }

    public int Count => _thumbnails.Length;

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

    /// <summary>Registers <paramref name="count"/> thumbnails, or returns null when DWM refuses.</summary>
    public static ThumbnailStrips? Create(IntPtr overlay, IntPtr source, WindowGeometry geometry, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var thumbs = new IntPtr[count];
        for (var i = 0; i < count; i++)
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

        return new ThumbnailStrips(thumbs, geometry, size);
    }

    /// <summary>Applies one animation frame. Destination rectangles are converted to overlay coordinates.</summary>
    public void Update(ReadOnlySpan<GenieStrip> strips, byte opacity, RectI overlayBounds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var frame = _geometry.Frame;
        var window = _geometry.WindowRect;
        for (var i = 0; i < _thumbnails.Length; i++)
        {
            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_RECTDESTINATION | DWM_TNP_RECTSOURCE | DWM_TNP_SOURCECLIENTAREAONLY,
                opacity = opacity,
                fSourceClientAreaOnly = 0,
            };

            if (i < strips.Length && strips[i].Visible && opacity > 0)
            {
                var s = strips[i];
                var d = s.Destination.Offset(-overlayBounds.Left, -overlayBounds.Top);
                props.rcDestination = new RECT(d.Left, d.Top, d.Right, d.Bottom);
                props.rcSource = MapSource(s.Source, frame, window);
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
                continue;
            }

            DwmUpdateThumbnailProperties(_thumbnails[i], ref props);
            _last[i] = props;
            _hasLast[i] = true;
        }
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
