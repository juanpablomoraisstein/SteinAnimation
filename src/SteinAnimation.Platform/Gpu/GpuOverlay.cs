using System.Numerics;
using System.Runtime.InteropServices;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Platform.Windows;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Vortice.Mathematics;
using RectI = SteinAnimation.Core.Geometry.RectI;

namespace SteinAnimation.Platform.Gpu;

/// <summary>One magnified taskbar icon.</summary>
/// <param name="Source">Icon area in the captured taskbar, in pixels.</param>
/// <param name="Destination">Where to draw it, in screen pixels.</param>
/// <param name="Button">The whole taskbar button, same coordinates as <paramref name="Source"/>.</param>
/// <param name="Shadow">Shadow strength, 0..1.</param>
/// <param name="Art">The application's own icon in high resolution, when it is what the taskbar shows.</param>
/// <param name="ArtArea">Where that icon is in the captured taskbar.</param>
/// <param name="ArtOpacity">0 shows the enlarged taskbar, 1 the high-resolution icon.</param>
public readonly record struct IconSprite(
    RectI Source, RectD Destination, RectI Button, double Shadow, IconTexture? Art = null, RectI ArtArea = default, double ArtOpacity = 0);

/// <summary>
/// Click-through, per-pixel transparent overlay drawn by Direct3D. Each frame is presented as a
/// whole, so it can never show half of one frame and half of the next.
/// </summary>
public sealed class GpuOverlay : IDisposable
{
    private const float ShadowOffset = 1.5f;

    private readonly GpuDevice _gpu;
    private readonly OverlayWindow _window;
    private readonly IDCompositionTarget _target;
    private readonly IDCompositionVisual _visual;
    private IDXGISwapChain1? _swapChain;
    private ID3D11RenderTargetView? _renderTarget;

    public GpuOverlay(GpuDevice gpu)
    {
        _gpu = gpu;
        _window = new OverlayWindow(directComposition: true);
        gpu.Composition.CreateTargetForHwnd(_window.Handle, true, out _target).CheckError();
        _visual = gpu.Composition.CreateVisual();
        _target.SetRoot(_visual).CheckError();
    }

    public bool IsShown => _window.IsShown;

    public RectI Bounds { get; private set; }

    /// <summary>Sets position and size. The window stays hidden until <see cref="Show"/>.</summary>
    public void Place(RectI bounds)
    {
        var resized = _swapChain is null || bounds.Width != Bounds.Width || bounds.Height != Bounds.Height;
        Bounds = bounds;
        if (!resized)
        {
            return;
        }

        _renderTarget?.Dispose();
        _renderTarget = null;
        if (_swapChain is null)
        {
            _swapChain = _gpu.Factory.CreateSwapChainForComposition(_gpu.Device, new SwapChainDescription1
            {
                Width = (uint)bounds.Width,
                Height = (uint)bounds.Height,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                BufferUsage = Usage.RenderTargetOutput,
                BufferCount = 2,
                SwapEffect = SwapEffect.FlipSequential,
                Scaling = Scaling.Stretch,
                AlphaMode = Vortice.DXGI.AlphaMode.Premultiplied,
            });
            _visual.SetContent(_swapChain).CheckError();
            _gpu.Composition.Commit().CheckError();
        }
        else
        {
            _gpu.Context.ClearState();
            _gpu.Context.Flush();
            _swapChain.ResizeBuffers(2, (uint)bounds.Width, (uint)bounds.Height).CheckError();
        }

        using var buffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        _renderTarget = _gpu.Device.CreateRenderTargetView(buffer);
    }

    /// <summary>Shows the window above everything else (and above the taskbar again, if that was raised).</summary>
    public void Show() => _window.Show(Bounds);

    public void Hide() => _window.Hide();

    /// <summary>Draws the window in <paramref name="texture"/> bent into its genie shape.</summary>
    public void DrawGenie(WindowCapture texture, RectD frame, DockEdge edge, in GenieFrame genie)
    {
        var x = DockSpace.ToDock(new PointD(1, 0), edge);
        var y = DockSpace.ToDock(new PointD(0, 1), edge);
        var source = DockSpace.ToDock(frame, edge);
        var origin = UvAt(frame, source.Left, source.Top, edge);
        var axisU = UvAt(frame, source.Right, source.Top, edge) - origin;
        var axisV = UvAt(frame, source.Left, source.Bottom, edge) - origin;
        _gpu.SetConstants(new GenieConstants
        {
            ToDock = new Vector4((float)x.X, (float)y.X, (float)x.Y, (float)y.Y),
            Walls = new Vector4((float)genie.Left, (float)genie.Right, (float)genie.DockLeft, (float)genie.DockRight),
            Path = new Vector4((float)genie.WindowTop, (float)genie.PathLength, (float)genie.Exponent, (float)genie.Curve),
            Span = new Vector4((float)genie.Top, (float)genie.Bottom, (float)genie.Rows, (float)genie.Opacity),
            Origin = new Vector4(origin, Bounds.Left, Bounds.Top),
            UvAxes = new Vector4(axisU, axisV.X, axisV.Y),
        });
        Clear();
        _gpu.Bind(_renderTarget!, Bounds.Width, Bounds.Height, _gpu.GenieVertex, _gpu.GeniePixel, texture.View!, PrimitiveTopology.TriangleList);
        _gpu.Context.Draw(3, 0);
        Present();
    }

    /// <param name="background">Snapshot of the bar used to cover the native icons, if available.</param>
    /// <param name="bar">Where the captured taskbar is on screen.</param>
    public void DrawIcons(WindowCapture texture, ScreenPatch? background, RectI bar, ReadOnlySpan<IconSprite> icons)
    {
        Clear();
        if (background is not null)
        {
            _gpu.Bind(_renderTarget!, Bounds.Width, Bounds.Height, _gpu.IconVertex, _gpu.PatchPixel, texture.View!, PrimitiveTopology.TriangleStrip);
            _gpu.Context.PSSetShaderResource(1, background.View);
            foreach (var icon in icons)
            {
                DrawIcon(icon, icon.Source.Offset(bar.Left, bar.Top).ToRectD(), icon.Art is null ? icon.ArtOpacity : 0);
            }
        }

        _gpu.Bind(_renderTarget!, Bounds.Width, Bounds.Height, _gpu.IconVertex, _gpu.IconPixel, texture.View!, PrimitiveTopology.TriangleStrip);
        foreach (var icon in icons)
        {
            _gpu.Context.PSSetShaderResource(1, icon.Art?.View!);
            _gpu.Context.VSSetShaderResource(1, icon.Art?.View!);
            DrawIcon(icon, icon.Destination, icon.Art is null ? 0 : icon.ArtOpacity);
        }

        Present();
    }

    public void Dispose()
    {
        _window.Hide();
        _renderTarget?.Dispose();
        _visual.Dispose();
        _target.Dispose();
        _swapChain?.Dispose();
        _window.Dispose();
    }

    private static Vector2 UvAt(RectD frame, double dockX, double dockY, DockEdge edge)
    {
        var p = DockSpace.FromDock(new PointD(dockX, dockY), edge);
        return new Vector2((float)((p.X - frame.Left) / frame.Width), (float)((p.Y - frame.Top) / frame.Height));
    }

    private void DrawIcon(in IconSprite icon, RectD d, double opacity)
    {
        _gpu.SetConstants(new IconConstants
        {
            Quad = new Vector4(
                (float)((d.Left - Bounds.Left) / Bounds.Width * 2 - 1), (float)(1 - (d.Top - Bounds.Top) / Bounds.Height * 2),
                (float)((d.Right - Bounds.Left) / Bounds.Width * 2 - 1), (float)(1 - (d.Bottom - Bounds.Top) / Bounds.Height * 2)),
            Source = new Vector4(icon.Source.Left, icon.Source.Top, icon.Source.Right, icon.Source.Bottom),
            ArtBox = new Vector4(icon.ArtArea.Left, icon.ArtArea.Top, icon.ArtArea.Width, (float)opacity),
            Style = new Vector4((float)icon.Shadow, ShadowOffset, icon.Button.Left, icon.Button.Right),
        });
        _gpu.Context.Draw(4, 0);
    }

    private void Clear() => _gpu.Context.ClearRenderTargetView(_renderTarget!, new Color4(0, 0, 0, 0));

    private void Present() => _swapChain!.Present(0, PresentFlags.None).CheckError();

    [StructLayout(LayoutKind.Sequential)]
    private struct GenieConstants
    {
        public Vector4 ToDock, Walls, Path, Span, Origin, UvAxes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconConstants
    {
        public Vector4 Quad, Source, ArtBox, Style;
    }
}
