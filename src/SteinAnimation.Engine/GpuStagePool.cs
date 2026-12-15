using SteinAnimation.Core.Dock;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Platform.Gpu;
using SteinAnimation.Platform.Windows;

namespace SteinAnimation.Engine;

/// <summary>What one effect needs to draw a window with the GPU: its live picture and a surface.</summary>
internal sealed class GpuStage : IDisposable
{
    public GpuStage(GpuDevice device)
    {
        Capture = new WindowCapture(device);
        try
        {
            Overlay = new GpuOverlay(device);
        }
        catch
        {
            Capture.Dispose();
            throw;
        }
    }

    public WindowCapture Capture { get; }

    public GpuOverlay Overlay { get; }

    public void Dispose()
    {
        Overlay.Dispose();
        Capture.Dispose();
    }
}

/// <summary>
/// Owns the GPU device of one render thread and reuses stages. Any GPU failure only makes
/// <see cref="Rent"/> return null: callers then use DWM thumbnails.
/// </summary>
internal sealed class GpuStagePool(IEngineLog log, string owner) : IDisposable
{
    private const int MaxIdle = 2;
    private const int MaxFailures = 3;
    private readonly Stack<GpuStage> _idle = new();
    private readonly Dictionary<IconArt, IconTexture> _icons = new(ReferenceEqualityComparer.Instance);
    private GpuDevice? _device;
    private int _rented;
    private int _failures;

    public AppIcons AppIcons { get; } = new();

    /// <summary>Creates the device and one stage ahead of time, so the first effect does not wait.</summary>
    public void Warm()
    {
        if (_idle.Count == 0 && Rent() is { } stage)
        {
            Return(stage);
        }
    }

    public GpuStage? Rent()
    {
        if (_failures >= MaxFailures)
        {
            return null;
        }

        try
        {
            if (_device is { IsHealthy: false })
            {
                if (_rented > 0)
                {
                    return null; // Recreated once the running effects let go of the lost device.
                }

                log.Write(LogLevel.Warning, $"{owner}: the GPU was reset; recreating the device.");
                Clear();
            }

            if (_device is null)
            {
                _device = GpuDevice.TryCreate(out var error);
                if (_device is null)
                {
                    _failures = MaxFailures;
                    log.Write(LogLevel.Warning, $"{owner}: GPU rendering unavailable, using strips ({error}).");
                    return null;
                }
            }

            var stage = _idle.Count > 0 ? _idle.Pop() : new GpuStage(_device);
            _rented++;
            return stage;
        }
        catch (Exception ex)
        {
            ReportFailure(ex);
            return null;
        }
    }

    public ScreenPatch? CaptureScreen(RectI area) => _device is null ? null : ScreenPatch.Capture(_device, area);

    /// <summary>Creates a texture owned by the caller.</summary>
    public IconTexture? CreateIcon(IconArt art) => _device is null ? null : new IconTexture(_device, art);

    /// <summary>Returns the shared texture of an application icon.</summary>
    public IconTexture? GetIcon(IconArt art)
    {
        if (!_icons.TryGetValue(art, out var texture) && _device is not null)
        {
            _icons[art] = texture = new IconTexture(_device, art);
        }

        return texture;
    }

    public void Return(GpuStage stage)
    {
        _rented--;
        stage.Overlay.Hide();
        stage.Capture.End();
        if (_idle.Count < MaxIdle && _device is { IsHealthy: true })
        {
            _idle.Push(stage);
        }
        else
        {
            stage.Dispose();
        }
    }

    public void ReportFailure(Exception ex)
    {
        _failures++;
        log.Write(LogLevel.Warning, $"{owner}: GPU rendering failed ({ex.Message}).");
    }

    /// <summary>Frees the device and its video memory. Rented stages must be returned first.</summary>
    public void Clear()
    {
        while (_idle.Count > 0)
        {
            _idle.Pop().Dispose();
        }

        foreach (var icon in _icons.Values)
        {
            icon.Dispose();
        }

        _icons.Clear();
        _device?.Dispose();
        _device = null;
    }

    public void Dispose() => Clear();
}
