using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Settings;
using SteinAnimation.Platform.Windows;

namespace SteinAnimation.Engine;

/// <summary>One running genie animation of one window.</summary>
internal sealed class GenieAnimation : IDisposable
{
    private readonly OverlayPool _pool;
    private readonly GpuStagePool? _gpuPool;
    private readonly OverlayWindow _overlay;
    private readonly ThumbnailStrips _thumbnails;
    private readonly GenieStrip[] _strips;
    private readonly AnimationTimeline _timeline;
    private readonly RectD _frame;
    private readonly DockTarget _target;
    private readonly GenieShape _shape;
    private readonly bool _smoothEdges;
    private HiddenWindow? _hidden;
    private GpuStage? _stage;
    private bool _gpuActive;
    private bool _completed;
    private bool _disposed;

    private GenieAnimation(IntPtr source, OverlayPool pool, OverlayWindow overlay, ThumbnailStrips thumbnails, AnimationTimeline timeline, RectD frame, DockTarget target, GenieShape shape, bool smoothEdges, HiddenWindow? hidden, GpuStagePool? gpuPool)
    {
        _gpuPool = gpuPool;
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

    /// <summary>True once frames come from the GPU renderer instead of thumbnail strips.</summary>
    public bool IsGpuActive => _gpuActive;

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
        OverlayPool pool,
        GpuStagePool? gpuPool = null)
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
        var animation = new GenieAnimation(source, pool, overlay, thumbs, timeline, frame, target, shape, detail.SmoothEdges, hidden, gpuPool);

        // Lay out the first frame before the overlay becomes visible to avoid a flash.
        animation.ApplyFrame(timeline.Progress(nowMs), bounds);
        overlay.Show(bounds);
        animation.StartGpu(geometry, bounds);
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
        ReleaseStage();
        _thumbnails.Dispose();
        _pool.Return(_overlay);
    }

    private void StartGpu(WindowGeometry geometry, RectI bounds)
    {
        _stage = _gpuPool?.Rent();
        if (_stage is null)
        {
            return;
        }

        try
        {
            _stage.Overlay.Place(bounds);
            if (!_stage.Capture.Begin(Source, geometry))
            {
                ReleaseStage();
            }
        }
        catch (Exception ex)
        {
            AbandonGpu(ex);
        }
    }

    /// <summary>
    /// Draws with the GPU when the live picture is ready (about 30 ms after the start, while the
    /// window has barely changed shape). Until then the strips show the same shape.
    /// </summary>
    private bool TryRenderGpu(double progress)
    {
        if (_stage is null)
        {
            return false;
        }

        try
        {
            if (!_stage.Capture.Update())
            {
                return false;
            }

            _stage.Overlay.DrawGenie(_stage.Capture, _frame, _target.Edge, GenieMesh.ComputeFrame(_frame, _target, progress, _shape));
            if (!_stage.Overlay.IsShown)
            {
                _stage.Overlay.Show();
                return false; // Keep the strips for this frame: the new surface appears with the next one.
            }

            if (!_gpuActive)
            {
                _gpuActive = true;
                _overlay.Hide();
            }

            return true;
        }
        catch (Exception ex)
        {
            AbandonGpu(ex);
            return false;
        }
    }

    private void AbandonGpu(Exception ex)
    {
        _gpuPool!.ReportFailure(ex);
        ReleaseStage();
    }

    private void ReleaseStage()
    {
        if (_stage is { } stage)
        {
            _stage = null;
            _gpuPool!.Return(stage);
        }

        if (_gpuActive && !_disposed)
        {
            _overlay.Show(_overlay.Bounds);
        }

        _gpuActive = false;
    }

    private void ApplyFrame(double progress, RectI bounds)
    {
        if (TryRenderGpu(progress))
        {
            return;
        }

        var opacity = GenieMesh.Build(_frame, _target, progress, _shape, _strips, _smoothEdges);
        _thumbnails.Update(_strips, opacity, bounds);
    }
}
