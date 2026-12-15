using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SteinAnimation.Core.Dock;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Settings;

namespace SteinAnimation.App.Controls;

/// <summary>
/// Interactive miniature taskbar: move the mouse over it to try the current Dock Magnification
/// options. Uses the same wave code as the real effect and renders only while something moves.
/// </summary>
public sealed class DockPreview : FrameworkElement
{
    public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(
        nameof(Settings), typeof(DockSettings), typeof(DockPreview),
        new FrameworkPropertyMetadata(new DockSettings(), (d, _) => ((DockPreview)d).StartRendering()));

    public static readonly DependencyProperty IsDarkProperty = DependencyProperty.Register(
        nameof(IsDark), typeof(bool), typeof(DockPreview),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private const int IconCount = 7;
    private const int ButtonWidth = 44;
    private const int BarHeight = 48;

    private static readonly Brush[] IconBrushes = [.. new[]
    {
        (0x2F80ED, 0x56CCF2), (0xF2994A, 0xF2C94C), (0x27AE60, 0x6FCF97), (0xEB5757, 0xF2A0A0), (0x9B51E0, 0xC58AF5),
        (0x1FA2A6, 0x63D6D0), (0x4F5BD5, 0x8E98F5), (0xD6409F, 0xF08CC8), (0x5B6675, 0x97A3B3),
    }.Select(c => CreateBrush(c.Item1, c.Item2))];

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly double[] _scales = [.. Enumerable.Repeat(1.0, IconCount)];
    private double? _cursorX;
    private double _lastFrame;
    private bool _rendering;

    public DockPreview()
    {
        ClipToBounds = true;
        Unloaded += (_, _) => StopRendering();
    }

    public DockSettings Settings
    {
        get => (DockSettings)GetValue(SettingsProperty);
        set => SetValue(SettingsProperty, value);
    }

    public bool IsDark
    {
        get => (bool)GetValue(IsDarkProperty);
        set => SetValue(IsDarkProperty, value);
    }

    private double BarTop => ActualHeight - BarHeight;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        _cursorX = p.Y >= BarTop ? p.X : null;
        StartRendering();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _cursorX = null;
        StartRendering();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bar = new Rect(0, BarTop, ActualWidth, BarHeight);
        dc.DrawRectangle(Fill(IsDark ? 0x20262E : 0xDCE6F2), null, new Rect(0, 0, ActualWidth, ActualHeight)); // also makes the whole area hit-testable
        dc.DrawRectangle(Fill(IsDark ? 0x14181D : 0xF3F6FA), null, bar);
        dc.DrawLine(new Pen(Fill(IsDark ? 0x3A424D : 0xC9D3DF), 1), bar.TopLeft, bar.TopRight);
        for (var i = 0; i < IconCount; i++)
        {
            var icon = DockWave.Magnify(DockWave.IconArea(ButtonAt(i)), _scales[i]);
            var s = _scales[i];
            var body = new Rect(icon.Left + 2 * s, icon.Top + 2 * s, 24 * s, 24 * s);
            dc.DrawRoundedRectangle(IconBrushes[i], null, body, 6 * s, 6 * s);
            dc.DrawEllipse(Brushes.White, null, new Point(body.Left + body.Width / 2, body.Top + body.Height / 2), 4.5 * s, 4.5 * s);
        }
    }

    private static SolidColorBrush Fill(int rgb)
    {
        var brush = new SolidColorBrush(ToColor(rgb));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateBrush(int top, int bottom)
    {
        var brush = new LinearGradientBrush(ToColor(top), ToColor(bottom), 90);
        brush.Freeze();
        return brush;
    }

    private static Color ToColor(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private RectI ButtonAt(int index)
    {
        var left = (int)((ActualWidth - IconCount * ButtonWidth) / 2) + index * ButtonWidth;
        var top = (int)BarTop;
        return new RectI(left, top, left + ButtonWidth, top + BarHeight);
    }

    private void StartRendering()
    {
        if (_rendering || !IsLoaded)
        {
            return;
        }

        _rendering = true;
        _lastFrame = _clock.Elapsed.TotalMilliseconds;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopRendering()
    {
        _rendering = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalMilliseconds;
        var moving = false;
        for (var i = 0; i < IconCount; i++)
        {
            var button = ButtonAt(i);
            var target = _cursorX is { } x ? DockWave.Scale(x - (button.Left + button.Right) / 2.0, ButtonWidth, Settings.Shape) : 1;
            var next = DockWave.Approach(_scales[i], target, now - _lastFrame, Settings.TimeConstantMs);
            moving |= next != _scales[i];
            _scales[i] = next;
        }

        _lastFrame = now;
        InvalidateVisual();
        if (!moving)
        {
            StopRendering();
        }
    }
}
