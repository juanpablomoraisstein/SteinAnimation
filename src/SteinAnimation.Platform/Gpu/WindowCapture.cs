using System.Runtime.InteropServices;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Platform.Windows;
using Vortice.Direct3D11;
using Vortice.DXGI;
using global::Windows.Foundation.Metadata;
using global::Windows.Graphics;
using global::Windows.Graphics.Capture;
using global::Windows.Graphics.DirectX;
using WinRT;
using GuidAttribute = System.Runtime.InteropServices.GuidAttribute;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Platform.Gpu;

/// <summary>
/// Live picture of another window as a GPU texture, even while that window is minimized: a DWM
/// thumbnail of it is shown at full size in a helper window far off screen, and that helper is
/// captured. Pixels stay in video memory; they are never read back, stored or sent.
/// Create, use and dispose on one thread that pumps messages.
/// </summary>
public sealed class WindowCapture : IDisposable
{
    private const int FarAway = -20000;
    private const uint HiddenStyle = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;

    private readonly GpuDevice _gpu;
    private readonly GraphicsCaptureItem _item;
    private IntPtr _host;
    private ThumbnailStrips? _thumbnail;
    private Task<Session>? _starting;
    private Session? _session;
    private Direct3D11CaptureFrame? _waiting;
    private ID3D11Texture2D? _texture;

    public WindowCapture(GpuDevice gpu)
    {
        _gpu = gpu;

        // Shown as a tool window first, so it never gets a taskbar button. Capture items are only
        // created for plain windows, so the style is dropped just for that call.
        _host = CreateWindowEx(HiddenStyle, "STATIC", "Stein Animation source", WS_POPUP, FarAway, FarAway, 64, 64, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_host == IntPtr.Zero)
        {
            throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}");
        }

        try
        {
            ShowWindow(_host, SW_SHOWNA);
            SetWindowLongPtr(_host, GWL_EXSTYLE, IntPtr.Zero);
            _item = CreateItem(_host);
            SetWindowLongPtr(_host, GWL_EXSTYLE, new IntPtr(HiddenStyle));
        }
        catch
        {
            DestroyWindow(_host);
            throw;
        }
    }

    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) && GraphicsCaptureSession.IsSupported();

    public int Width { get; private set; }

    public int Height { get; private set; }

    /// <summary>The picture, with mipmaps; null until the first frame arrives.</summary>
    internal ID3D11ShaderResourceView? View { get; private set; }

    /// <summary>Starts capturing the visible frame of <paramref name="source"/>. Returns false when DWM refuses it.</summary>
    public bool Begin(IntPtr source, WindowGeometry geometry)
    {
        End();
        Width = geometry.Frame.Width;
        Height = geometry.Frame.Height;
        if (Width <= 0 || Height <= 0 || Width > 16384 || Height > 16384)
        {
            return false;
        }

        var bounds = new RectI(FarAway, FarAway, FarAway + Width, FarAway + Height);
        SetWindowPos(_host, IntPtr.Zero, bounds.Left, bounds.Top, Width, Height, SWP_NOACTIVATE | SWP_NOZORDER);
        _thumbnail = ThumbnailStrips.Create(_host, source, geometry, 1);
        if (_thumbnail is null)
        {
            return false;
        }

        Span<GenieStrip> whole = [new GenieStrip { Visible = true, Source = new RectD(0, 0, 1, 1), Destination = bounds }];
        _thumbnail.Update(whole, 255, bounds);

        // Creating a session blocks for about 15 ms: keep that off the render thread.
        var size = new SizeInt32 { Width = Width, Height = Height };
        _starting = Task.Run(() => new Session(_gpu, _item, size));
        return true;
    }

    /// <summary>Takes the newest frame, if any. Returns true once there is something to draw.</summary>
    /// <param name="hold">Keep drawing the current frame. The newest one is set aside for later, because
    /// Windows does not send another until the window changes again.</param>
    public bool Update(bool hold = false)
    {
        if (_session is null)
        {
            if (_starting is not { IsCompleted: true } ready)
            {
                return false;
            }

            _starting = null;
            _session = ready.GetAwaiter().GetResult();
        }

        var newest = _waiting;
        _waiting = null;
        while (_session.Pool.TryGetNextFrame() is { } frame)
        {
            newest?.Dispose();
            newest = frame;
        }

        if (hold && View is not null)
        {
            _waiting = newest;
        }
        else if (newest is not null)
        {
            using (newest)
            {
                // A frame composed before the helper reached its final size would be incomplete.
                if (newest.ContentSize.Width == Width && newest.ContentSize.Height == Height)
                {
                    CopyFrame(newest);
                }
            }
        }

        return View is not null;
    }

    public void End()
    {
        var starting = _starting;
        _starting = null;
        if (starting is not null)
        {
            // Wait: the session uses the device and the helper window, which may be disposed next.
            try
            {
                starting.GetAwaiter().GetResult().Dispose();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
            {
                // It never started, so there is nothing to stop.
            }
        }

        _waiting?.Dispose();
        _waiting = null;
        _session?.Dispose();
        _session = null;
        _thumbnail?.Dispose();
        _thumbnail = null;
        View?.Dispose();
        View = null;
        _texture?.Dispose();
        _texture = null;
    }

    public void Dispose()
    {
        End();
        if (_host != IntPtr.Zero)
        {
            DestroyWindow(_host);
            _host = IntPtr.Zero;
        }
    }

    private static GraphicsCaptureItem CreateItem(IntPtr hwnd)
    {
        const string Name = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(Name, Name.Length, out var text));
        var factory = IntPtr.Zero;
        var pointer = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(text, typeof(IGraphicsCaptureItemInterop).GUID, out factory));
            var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory);
            pointer = interop.CreateForWindow(hwnd, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"));
            return GraphicsCaptureItem.FromAbi(pointer);
        }
        finally
        {
            if (pointer != IntPtr.Zero)
            {
                Marshal.Release(pointer);
            }

            if (factory != IntPtr.Zero)
            {
                Marshal.Release(factory);
            }

            _ = WindowsDeleteString(text);
        }
    }

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr className, in Guid iid, out IntPtr factory);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string text, int length, out IntPtr handle);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr handle);

    private void CopyFrame(Direct3D11CaptureFrame frame)
    {
        if (_texture is null)
        {
            _texture = _gpu.Device.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)Width,
                Height = (uint)Height,
                MipLevels = 0,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget,
                MiscFlags = ResourceOptionFlags.GenerateMips,
            });
            View = _gpu.Device.CreateShaderResourceView(_texture);
        }

        using var surface = frame.Surface;
        using var source = new ID3D11Texture2D(surface.As<IDirect3DDxgiInterfaceAccess>().GetInterface(typeof(ID3D11Texture2D).GUID));
        _gpu.Context.CopySubresourceRegion(_texture, 0, 0, 0, 0, source, 0);
        _gpu.Context.GenerateMips(View!);
    }

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow(IntPtr window, in Guid iid);

        IntPtr CreateForMonitor(IntPtr monitor, in Guid iid);
    }

    [ComImport]
    [Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        IntPtr GetInterface(in Guid iid);
    }

    private sealed class Session : IDisposable
    {
        private readonly GraphicsCaptureSession _session;

        public Session(GpuDevice gpu, GraphicsCaptureItem item, SizeInt32 size)
        {
            Pool = Direct3D11CaptureFramePool.CreateFreeThreaded(gpu.WinRt, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, size);
            _session = Pool.CreateCaptureSession(item);
            if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
            {
                _session.IsCursorCaptureEnabled = false;
            }

            _session.StartCapture();
        }

        public Direct3D11CaptureFramePool Pool { get; }

        public void Dispose()
        {
            _session.Dispose();
            Pool.Dispose();
        }
    }
}
