using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Layout;
using SteinAnimation.Core.Settings;

namespace SteinAnimation.App.Controls;

/// <summary>
/// Interactive preview: a miniature desktop where a sample window plays the genie effect using the
/// exact same mesh code as the real engine. Renders only while animating.
/// </summary>
public sealed class GeniePreview : FrameworkElement
{
    public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(
        nameof(Settings), typeof(GenieSettings), typeof(GeniePreview),
        new FrameworkPropertyMetadata(new GenieSettings(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsDarkProperty = DependencyProperty.Register(
        nameof(IsDark), typeof(bool), typeof(GeniePreview),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GeniePreview)d)._windowImage = null));

    /// <summary>Mesh is computed at this many units per DIP, for smoother strips.</summary>
    private const double MeshScale = 2.0;
    private const double PauseMs = 450;
    private const double TaskbarHeight = 30;

    private readonly Stopwatch _clock = new();
    private BitmapSource? _windowImage;
    private AnimationTimeline? _timeline;
    private Phase _phase = Phase.Idle;
    private double _phaseStart;
    private double _mouseX = double.NaN;
    private bool _rendering;

    public GeniePreview()
    {
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        ToolTip = "Clique para reproduzir";
        Unloaded += (_, _) => StopRendering();
    }

    private enum Phase
    {
        Idle,
        Minimizing,
        Hidden,
        Restoring,
    }

    public GenieSettings Settings
    {
        get => (GenieSettings)GetValue(SettingsProperty);
        set => SetValue(SettingsProperty, value);
    }

    public bool IsDark
    {
        get => (bool)GetValue(IsDarkProperty);
        set => SetValue(IsDarkProperty, value);
    }

    public bool IsPlaying => _phase != Phase.Idle;

    /// <summary>Plays minimize, a short pause, then restore.</summary>
    public void Play()
    {
        _clock.Restart();
        StartPhase(Phase.Minimizing);
        if (!_rendering)
        {
            _rendering = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        Play();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _mouseX = e.GetPosition(this).X;
    }

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsInfinity(availableSize.Width) ? 420 : availableSize.Width,
        double.IsInfinity(availableSize.Height) ? 260 : availableSize.Height);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 40 || h < 40)
        {
            return;
        }

        DrawDesktop(dc, w, h);
        var windowRect = SampleWindowRect(w, h);
        var settings = Settings ?? new GenieSettings();
        _windowImage ??= RenderSampleWindow(windowRect.Width, windowRect.Height);

        var progress = _phase switch
        {
            Phase.Minimizing or Phase.Restoring => _timeline!.Progress(_clock.Elapsed.TotalMilliseconds),
            Phase.Hidden => 1.0,
            _ => 0.0,
        };

        if (progress <= 0)
        {
            dc.DrawImage(_windowImage, windowRect);
            return;
        }

        if (progress >= 1)
        {
            return;
        }

        var frame = new RectD(windowRect.Left * MeshScale, windowRect.Top * MeshScale, windowRect.Right * MeshScale, windowRect.Bottom * MeshScale);
        var target = PreviewTarget(settings, w, h);
        // One strip per pixel looks like the GPU renderer; the preview is small enough for that.
        var count = settings.GpuRendering
            ? GenieMesh.ComputeStripCount(frame, DockEdge.Bottom, 1, 800)
            : GenieMesh.ComputeStripCount(frame, DockEdge.Bottom, settings.Detail.StripPixels, settings.Detail.MaxStrips);
        Span<GenieStrip> strips = new GenieStrip[count];
        var opacity = GenieMesh.Build(frame, target, progress, settings.Shape, strips, settings.SmoothEdges);

        dc.PushOpacity(opacity / 255.0);
        foreach (var s in strips)
        {
            if (!s.Visible)
            {
                continue;
            }

            if (s.HasFringe)
            {
                DrawBand(dc, s.FringeSource, s.FringeDestination, GenieMesh.FringeOpacity);
            }

            DrawBand(dc, s.Source, s.Destination, 1);
        }

        dc.Pop();
    }

    private void DrawBand(DrawingContext dc, RectD source, RectI d, double opacity)
    {
        var brush = new ImageBrush(_windowImage)
        {
            Viewbox = new Rect(source.Left, source.Top, Math.Max(0.0001, source.Width), Math.Max(0.0001, source.Height)),
            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            Stretch = Stretch.Fill,
            Opacity = opacity,
        };
        brush.Freeze();
        dc.DrawRectangle(brush, null, new Rect(d.Left / MeshScale, d.Top / MeshScale, d.Width / MeshScale, d.Height / MeshScale));
    }

    private DockTarget PreviewTarget(GenieSettings settings, double w, double h)
    {
        var y = (h - TaskbarHeight / 2) * MeshScale;
        var iconX = TaskbarIconX(w, 3);
        var x = settings.TargetMode switch
        {
            TargetMode.TaskbarStart => TaskbarStartX(),
            TargetMode.MouseCursor when !double.IsNaN(_mouseX) => _mouseX,
            TargetMode.MouseCursor => iconX,
            _ => iconX,
        };
        return new DockTarget(DockEdge.Bottom, new PointD(x * MeshScale, y), 22 * MeshScale);
    }

    private static Rect SampleWindowRect(double w, double h)
    {
        var width = Math.Min(w * 0.46, 300);
        var height = Math.Min((h - TaskbarHeight) * 0.6, width * 0.66);
        return new Rect(w * 0.12, (h - TaskbarHeight) * 0.1, width, height);
    }

    private static double TaskbarIconX(double w, int index) => w / 2 + (index - 3) * 26;

    private static double TaskbarStartX() => 22;

    private void DrawDesktop(DrawingContext dc, double w, double h)
    {
        var wallpaper = new LinearGradientBrush(
            IsDark ? Color.FromRgb(0x1B, 0x23, 0x48) : Color.FromRgb(0x7F, 0xB2, 0xFF),
            IsDark ? Color.FromRgb(0x4A, 0x1F, 0x5C) : Color.FromRgb(0xC9, 0x9B, 0xFF),
            45);
        wallpaper.Freeze();
        dc.DrawRoundedRectangle(wallpaper, null, new Rect(0, 0, w, h), 10, 10);

        var bar = new SolidColorBrush(IsDark ? Color.FromArgb(0xE6, 0x20, 0x20, 0x24) : Color.FromArgb(0xE6, 0xF3, 0xF3, 0xF3));
        bar.Freeze();
        dc.DrawRectangle(bar, null, new Rect(0, h - TaskbarHeight, w, TaskbarHeight));

        var colors = new[] { "#0078D4", "#FFB900", "#E74856", "#7C5CFF", "#16C60C", "#00B7C3", "#8E8CD8" };
        for (var i = 0; i < colors.Length; i++)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
            b.Freeze();
            var x = TaskbarIconX(w, i);
            dc.DrawRoundedRectangle(b, null, new Rect(x - 9, h - TaskbarHeight + 6, 18, 18), 4, 4);
        }
    }

    private BitmapSource RenderSampleWindow(double width, double height)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var body = new SolidColorBrush(IsDark ? Color.FromRgb(0x2B, 0x2B, 0x2F) : Colors.White);
            var title = new SolidColorBrush(IsDark ? Color.FromRgb(0x38, 0x38, 0x3E) : Color.FromRgb(0xEE, 0xEE, 0xF2));
            var line = new SolidColorBrush(IsDark ? Color.FromRgb(0x55, 0x55, 0x60) : Color.FromRgb(0xD8, 0xD8, 0xE0));
            dc.DrawRoundedRectangle(body, null, new Rect(0, 0, width, height), 8, 8);
            dc.DrawRoundedRectangle(title, null, new Rect(0, 0, width, 26), 8, 8);
            dc.DrawRectangle(title, null, new Rect(0, 14, width, 12));
            var dots = new[] { Color.FromRgb(0xFF, 0x5F, 0x57), Color.FromRgb(0xFE, 0xBC, 0x2E), Color.FromRgb(0x28, 0xC8, 0x40) };
            for (var i = 0; i < 3; i++)
            {
                dc.DrawEllipse(new SolidColorBrush(dots[i]), null, new Point(14 + i * 16, 13), 5, 5);
            }

            var hero = new LinearGradientBrush(Color.FromRgb(0x7C, 0x5C, 0xFF), Color.FromRgb(0x00, 0xB7, 0xC3), 20);
            dc.DrawRoundedRectangle(hero, null, new Rect(12, 38, width - 24, height * 0.38), 6, 6);
            for (var i = 0; i < 4; i++)
            {
                var y = 46 + height * 0.38 + i * 14;
                if (y + 6 > height - 8)
                {
                    break;
                }

                dc.DrawRoundedRectangle(line, null, new Rect(12, y, (width - 24) * (i % 2 == 0 ? 0.9 : 0.6), 6), 3, 3);
            }
        }

        var bmp = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(width * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(height * dpi.DpiScaleY)),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private void StartPhase(Phase phase)
    {
        _phase = phase;
        _phaseStart = _clock.Elapsed.TotalMilliseconds;
        var s = Settings ?? new GenieSettings();
        _timeline = phase switch
        {
            Phase.Minimizing => new AnimationTimeline(s.EffectiveDurationMs, s.Easing, AnimationDirection.Minimize, _phaseStart),
            Phase.Restoring => new AnimationTimeline(s.EffectiveDurationMs, s.Easing, AnimationDirection.Restore, _phaseStart),
            _ => _timeline,
        };
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalMilliseconds;
        switch (_phase)
        {
            case Phase.Minimizing when _timeline!.IsComplete(now):
                StartPhase(Phase.Hidden);
                break;
            case Phase.Hidden when now - _phaseStart > PauseMs:
                StartPhase(Phase.Restoring);
                break;
            case Phase.Restoring when _timeline!.IsComplete(now):
                _phase = Phase.Idle;
                StopRendering();
                break;
        }

        InvalidateVisual();
    }

    private void StopRendering()
    {
        if (_rendering)
        {
            CompositionTarget.Rendering -= OnRendering;
            _rendering = false;
        }
    }
}
