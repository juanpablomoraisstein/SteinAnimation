using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Settings;
using SteinAnimation.Platform.Windows;

namespace SteinAnimation.Engine;

/// <summary>One running genie animation of one window.</summary>
internal sealed class GenieAnimation : IDisposable
{
    private readonly OverlayPool _pool;
    private readonly OverlayWindow _overlay;
    private readonly ThumbnailStrips _thumbnails;
    private readonly GenieStrip[] _strips;
    private readonly AnimationTimeline _timeline;
    private readonly RectD _frame;
    private readonly DockTarget _target;
    private readonly GenieShape _shape;
    private readonly bool _smoothEdges;
    private HiddenWindow? _hidden;
    private bool _completed;
    private bool _disposed;

    private GenieAnimation(IntPtr source, OverlayPool pool, OverlayWindow overlay, ThumbnailStrips thumbnails, AnimationTimeline timeline, RectD frame, DockTarget target, GenieShape shape, bool smoothEdges, HiddenWindow? hidden)
    {
        Source = source;
        _pool = pool;
        _overlay = overlay;
        _thumbnails = thumbnails;
        _strips = new GenieStrip[thumbnails.Count];
        _timeline = timeline;
        _frame = frame;
        _target = target;
        _shape = shape;
        _smoothEdges = smoothEdges;
        _hidden = hidden;
    }

    public IntPtr Source { get; }

    public AnimationDirection Direction => _timeline.Direction;

    public IntPtr HiddenHandle => _hidden?.Handle ?? IntPtr.Zero;

    /// <summary>Creates the overlay and thumbnails, or returns null when DWM refuses the source window.</summary>
    public static GenieAnimation? Create(
        IntPtr source,
        WindowGeometry geometry,
        DockTarget target,
        GenieShape shape,
        EffectDetail detail,
        double durationMs,
        EasingKind easing,
        AnimationDirection direction,
        double nowMs,
        HiddenWindow? hidden,
        OverlayPool pool)
    {
        var frame = geometry.Frame.ToRectD();
        var count = GenieMesh.ComputeStripCount(frame, target.Edge, detail.StripPixels, detail.MaxStrips);
        var targetRect = new RectD(
            target.Center.X - target.Width, target.Center.Y - target.Width,
            target.Center.X + target.Width, target.Center.Y + target.Width);
        var bounds = frame.Union(targetRect).Inflate(2).ToRectI();

        var overlay = pool.Rent();
        var thumbs = ThumbnailStrips.Create(overlay.Handle, source, geometry, count, detail.SmoothEdges);
        if (thumbs is null)
        {
            pool.Return(overlay);
            return null;
        }

        var timeline = new AnimationTimeline(durationMs, easing, direction, nowMs);
        var animation = new GenieAnimation(source, pool, overlay, thumbs, timeline, frame, target, shape, detail.SmoothEdges, hidden);

        // Lay out the first frame before the overlay becomes visible to avoid a flash.
        animation.ApplyFrame(timeline.Progress(nowMs), bounds);
        overlay.Show(bounds);
        return animation;
    }

    /// <summary>Renders the frame for <paramref name="nowMs"/>. Returns false once the animation has finished.</summary>
    public bool Render(double nowMs)
    {
        if (_disposed)
        {
            return false;
        }

        if (_completed)
        {
            // The last frame has been on screen for one composition pass; the real window
            // (if any) is visible again underneath, so the overlay can go.
            return false;
        }

        ApplyFrame(_timeline.Progress(nowMs), _overlay.Bounds);
        if (_timeline.IsComplete(nowMs))
        {
            _completed = true;
            ReleaseHiddenWindow();
        }

        return true;
    }

    public void Reverse(double nowMs)
    {
        _completed = false;
        _timeline.Reverse(nowMs);
    }

    public void AttachHiddenWindow(HiddenWindow hidden) => _hidden = hidden;

    public void ReleaseHiddenWindow()
    {
        _hidden?.Dispose();
        _hidden = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseHiddenWindow();
        _thumbnails.Dispose();
        _pool.Return(_overlay);
    }

    private void ApplyFrame(double progress, RectI bounds)
    {
        var opacity = GenieMesh.Build(_frame, _target, progress, _shape, _strips, _smoothEdges);
        _thumbnails.Update(_strips, opacity, bounds);
    }
}
