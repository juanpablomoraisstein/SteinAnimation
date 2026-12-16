using SteinAnimation.Core.Dock;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Settings;
using SteinAnimation.Platform.Gpu;
using SteinAnimation.Platform.Windows;

namespace SteinAnimation.Engine;

internal enum DockBarState
{
    /// <summary>Nothing changed in this frame.</summary>
    Settled,
    Moving,

    /// <summary>The cursor left and every icon is back to its normal size.</summary>
    Finished,
}

/// <summary>Magnified icons of one taskbar, from the moment the cursor enters until they shrink back.</summary>
internal sealed class DockBar : IDisposable
{
    private const double RefreshMs = 600;
    private const double RaiseMs = 200;
    private const double LongPressMs = 180;

    /// <summary>
    /// Windows shrinks and bounces an icon when it is clicked. The picture of the bar is held for that
    /// long after the click, so that the enlarged icon does not change shape.
    /// </summary>
    private const double HoldAfterClickMs = 700;
    private const double VisibleScale = 1.004;
    private const double MaxShadow = 0.55;

    /// <summary>The high-resolution icon fades in over this much growth, so the swap is not visible.</summary>
    private const double ArtFadeScale = 0.12;

    private readonly IntPtr _taskbar;
    private readonly IEngineLog _log;
    private readonly GpuStagePool? _gpuPool;
    private readonly List<IconSprite> _sprites = [];
    private GpuStage? _stage;
    private ScreenPatch? _background;
    private bool _gpuActive;
    private readonly Dictionary<string, (IconTexture Texture, int X, int Y)?> _art = new(StringComparer.OrdinalIgnoreCase);
    private IconTexture? _startLogo;
    private RectI[] _buttons = [];
    private string?[] _appIds = [];
    private RectI _bar;
    private OverlayWindow? _overlay;
    private ThumbnailStrips? _thumbnails;
    private GenieStrip[] _strips = [];
    private double[] _scales = [];
    private double[] _targets = [];
    private Task<IReadOnlyList<TaskbarButton>>? _locating;
    private double _nextRefresh;
    private double _nextRaise;
    private double _pressedSince = double.NaN;
    private double _clickedUntil;
    private bool _layoutChanged;

    public DockBar(IntPtr taskbar, IEngineLog log, GpuStagePool? gpuPool)
    {
        _taskbar = taskbar;
        _log = log;
        _gpuPool = gpuPool;
        if (TaskbarIcons.GetBounds(taskbar) is { } bar)
        {
            _bar = bar;
            StartGpu(bar);
        }
    }

    /// <summary>Snapshot of the current scales.</summary>
    public IReadOnlyList<double> Scales => [.. _scales];

    /// <param name="cursorX">Cursor position on this taskbar, or null when it is elsewhere.</param>
    public DockBarState Render(int? cursorX, DockSettings settings, double nowMs, double elapsedMs)
    {
        if (TaskbarIcons.GetBounds(_taskbar) is not { } bar)
        {
            return DockBarState.Finished; // Explorer closed or hid this taskbar.
        }

        if (IsLongPress(nowMs))
        {
            cursorX = null; // The user is dragging icons around: get out of the way.
        }

        UpdateButtons(bar, cursorX is not null, nowMs);
        if (_buttons.Length == 0)
        {
            return cursorX is null ? DockBarState.Finished : DockBarState.Settled;
        }

        var moving = false;
        var anyVisible = false;
        var pitch = DockWave.Pitch(_buttons);
        for (var i = 0; i < _buttons.Length; i++)
        {
            var center = bar.Left + (_buttons[i].Left + _buttons[i].Right) / 2.0;
            _targets[i] = cursorX is { } x ? DockWave.Scale(x - center, pitch, settings.Shape) : 1;
            var next = DockWave.Approach(_scales[i], _targets[i], elapsedMs, settings.TimeConstantMs);
            moving |= next != _scales[i];
            _scales[i] = next;
            anyVisible |= next > VisibleScale;
        }

        if (!anyVisible && !moving)
        {
            _overlay?.Hide();
            _stage?.Overlay.Hide();
            return cursorX is null ? DockBarState.Finished : DockBarState.Settled;
        }

        if (TryRenderGpu(bar, nowMs))
        {
            // A click raises the taskbar over the icons: keep up with it frame by frame.
            return moving || IsClicked(nowMs) ? DockBarState.Moving : DockBarState.Settled;
        }

        if (!EnsureOverlay(bar, nowMs))
        {
            return DockBarState.Finished;
        }

        Draw(bar);
        // Keep rendering until the GPU takes over.
        return moving || _stage is not null || IsClicked(nowMs) ? DockBarState.Moving : DockBarState.Settled;
    }

    public void Dispose()
    {
        ReleaseStage();
        _thumbnails?.Dispose();
        _thumbnails = null;
        _overlay?.Dispose();
        _overlay = null;
    }

    private void StartGpu(RectI bar)
    {
        _stage = _gpuPool?.Rent();
        if (_stage is null)
        {
            return;
        }

        try
        {
            _gpuPool!.AppIcons.RetryMissing();

            // Nothing of ours covers the bar yet, so this is its real background.
            _background = _gpuPool.CaptureScreen(bar);
            _stage.Overlay.Place(OverlayBounds(bar));
            if (!_stage.Capture.Begin(_taskbar, new WindowGeometry(bar, bar, false)))
            {
                ReleaseStage();
            }
        }
        catch (Exception ex)
        {
            AbandonGpu(ex);
        }
    }

    private bool TryRenderGpu(RectI bar, double nowMs)
    {
        if (_stage is null)
        {
            return false;
        }

        if (bar.Width != _stage.Capture.Width || bar.Height != _stage.Capture.Height)
        {
            ReleaseStage(); // The bar changed size: strips take over until the next visit.
            return false;
        }

        try
        {
            if (!_stage.Capture.Update(hold: !_layoutChanged && IsClicked(nowMs)))
            {
                return false;
            }

            _sprites.Clear();
            for (var i = 0; i < _buttons.Length; i++)
            {
                if (_scales[i] > VisibleScale)
                {
                    var icon = DockWave.IconArea(_buttons[i]);
                    var d = DockWave.Magnify(icon, _scales[i]);
                    var destination = new RectD(d.Left + bar.Left, d.Top + bar.Top, d.Right + bar.Left, d.Bottom + bar.Top);
                    var shadow = Math.Min(1, (_scales[i] - 1) / 0.6) * MaxShadow;
                    var opacity = Math.Min(1, (_scales[i] - 1) / ArtFadeScale);
                    _sprites.Add(FindArt(i) is { } art
                        ? new IconSprite(icon, destination, _buttons[i], shadow, art.Texture, art.Area, opacity)
                        : new IconSprite(icon, destination, _buttons[i], shadow, null, DockWave.PlainIcon(_buttons[i]), opacity));
                }
            }

            _stage.Overlay.Place(OverlayBounds(bar));
            _stage.Overlay.DrawIcons(_stage.Capture, _background, bar, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_sprites));
            if (!_stage.Overlay.IsShown || nowMs >= _nextRaise || IsClicked(nowMs))
            {
                _nextRaise = nowMs + RaiseMs;
                _stage.Overlay.Show();
            }

            if (!_gpuActive)
            {
                _gpuActive = true;
                _overlay?.Hide();
            }

            return true;
        }
        catch (Exception ex)
        {
            AbandonGpu(ex);
            return false;
        }
    }

    /// <summary>The app's own icon and its place on the bar, if it is the picture the bar is showing.</summary>
    private (IconTexture Texture, RectI Area)? FindArt(int index)
    {
        if (_appIds[index] is not { } id || _background is null)
        {
            return null;
        }

        var plain = DockWave.PlainIcon(_buttons[index]);
        if (!_art.TryGetValue(id, out var known))
        {
            IconArt? icon;
            if (id == TaskbarIcons.StartButton)
            {
                icon = StartLogo.Create(_background.Pixels, _background.Width, _background.Height, plain);
            }
            else if (!_gpuPool!.AppIcons.TryGet(id, out icon))
            {
                return null; // Still loading.
            }

            if (icon is not null
                && IconMatch.Find(icon, _background.Pixels, _background.Width, _background.Height, plain) is { } place
                && (id == TaskbarIcons.StartButton ? _startLogo = _gpuPool!.CreateIcon(icon) : _gpuPool!.GetIcon(icon)) is { } texture)
            {
                known = (texture, place.Left - plain.Left, place.Top - plain.Top);
            }

            _art[id] = known;
        }

        return known is { } art ? (art.Texture, plain.Offset(art.X, art.Y)) : null;
    }

    private void AbandonGpu(Exception ex)
    {
        _gpuPool!.ReportFailure(ex);
        ReleaseStage();
    }

    private void ReleaseStage()
    {
        _background?.Dispose();
        _background = null;
        _gpuActive = false;
        _art.Clear();
        _startLogo?.Dispose();
        _startLogo = null;
        if (_stage is { } stage)
        {
            _stage = null;
            _gpuPool!.Return(stage);
        }
    }

    private static RectI OverlayBounds(RectI bar) => new(bar.Left, bar.Top - bar.Height, bar.Right, bar.Bottom);

    private bool IsClicked(double nowMs) => nowMs < _clickedUntil;

    private bool IsLongPress(double nowMs)
    {
        if (!TaskbarIcons.IsMouseButtonDown())
        {
            _pressedSince = double.NaN;
            return false;
        }

        if (double.IsNaN(_pressedSince))
        {
            _pressedSince = nowMs;
            _layoutChanged = false;
        }

        _clickedUntil = nowMs + HoldAfterClickMs;
        return nowMs - _pressedSince > LongPressMs;
    }

    /// <summary>Locates the buttons in the background and swaps them in when they changed.</summary>
    private void UpdateButtons(RectI bar, bool hovered, double nowMs)
    {
        if (_locating is { IsCompleted: true } done)
        {
            _locating = null;
            if (done.IsFaulted)
            {
                _log.Write(LogLevel.Warning, $"Could not read the taskbar icons: {done.Exception!.GetBaseException().Message}");
            }
            else if (done.Result.Select(b => b.Bounds).ToArray() is var buttons
                && (!buttons.SequenceEqual(_buttons) || !done.Result.Select(b => b.AppId).SequenceEqual(_appIds)))
            {
                _appIds = [.. done.Result.Select(b => b.AppId)];
                _scales = DockWave.CarryOver(_buttons, _scales, buttons);
                _targets = new double[buttons.Length];
                if (buttons.Length != _buttons.Length)
                {
                    _thumbnails?.Dispose();
                    _thumbnails = null;
                }

                _buttons = buttons;
                _layoutChanged = true; // A held picture would have the icons in other places.
            }
        }

        if (hovered && _locating is null && nowMs >= _nextRefresh)
        {
            _nextRefresh = nowMs + RefreshMs;
            _locating = Task.Run(() => TaskbarIcons.Locate(_taskbar));
        }
    }

    private bool EnsureOverlay(RectI bar, double nowMs)
    {
        _overlay ??= new OverlayWindow();
        if (_thumbnails is null || bar.Width != _bar.Width || bar.Height != _bar.Height)
        {
            _thumbnails?.Dispose();
            _thumbnails = ThumbnailStrips.Create(_overlay.Handle, _taskbar, new WindowGeometry(bar, bar, false), _buttons.Length);
            if (_thumbnails is null)
            {
                _log.Write(LogLevel.Warning, "DWM refused thumbnails of the taskbar.");
                return false;
            }

            _strips = new GenieStrip[_buttons.Length];
        }

        // Re-showing also puts the overlay above the taskbar again after a click raised it.
        var bounds = OverlayBounds(bar);
        if (bounds != _overlay.Bounds || !_overlay.IsShown || nowMs >= _nextRaise || IsClicked(nowMs))
        {
            _bar = bar;
            _nextRaise = nowMs + RaiseMs;
            if (!_overlay.IsShown)
            {
                _overlay.Prepare(bounds);
                Draw(bar);
            }

            _overlay.Show(bounds);
        }

        return true;
    }

    private void Draw(RectI bar)
    {
        for (var i = 0; i < _buttons.Length; i++)
        {
            ref var strip = ref _strips[i];
            strip.Visible = _scales[i] > VisibleScale;
            if (!strip.Visible)
            {
                continue;
            }

            var icon = DockWave.IconArea(_buttons[i]);
            strip.Source = new RectD(
                (double)icon.Left / bar.Width, (double)icon.Top / bar.Height,
                (double)icon.Right / bar.Width, (double)icon.Bottom / bar.Height);
            strip.Destination = DockWave.Magnify(icon, _scales[i]).ToRectI().Offset(bar.Left, bar.Top);
        }

        _thumbnails!.Update(_strips, 255, _overlay!.Bounds);
    }
}
