using System.Runtime.InteropServices;
using SteinAnimation.Core.Geometry;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace SteinAnimation.Platform.Gpu;

/// <summary>
/// One snapshot of a small screen area (the taskbar) in video memory. Used to paint the bar's own
/// background over a native icon while its enlarged copy is shown. Never stored or sent.
/// </summary>
public sealed class ScreenPatch : IDisposable
{
    private const uint SrcCopy = 0x00CC0020;
    private readonly ID3D11Texture2D _texture;

    private readonly byte[] _pixels;

    private ScreenPatch(GpuDevice gpu, int width, int height, IntPtr pixels)
    {
        Width = width;
        Height = height;
        _pixels = new byte[width * height * 4];
        Marshal.Copy(pixels, _pixels, 0, _pixels.Length);
        _texture = gpu.Device.CreateTexture2D(
            new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.ShaderResource),
            new[] { new SubresourceData(pixels, (uint)(width * 4)) });
        View = gpu.Device.CreateShaderResourceView(_texture);
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>BGRA, top row first.</summary>
    public ReadOnlySpan<byte> Pixels => _pixels;

    internal ID3D11ShaderResourceView View { get; }

    /// <summary>Returns null when the screen cannot be read (for example on the secure desktop).</summary>
    public static ScreenPatch? Capture(GpuDevice gpu, RectI area)
    {
        ArgumentNullException.ThrowIfNull(gpu);
        if (area.IsEmpty)
        {
            return null;
        }

        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
        {
            return null;
        }

        var memory = CreateCompatibleDC(screen);
        var info = new BitmapInfo { Size = 40, Width = area.Width, Height = -area.Height, Planes = 1, BitCount = 32 };
        var bitmap = CreateDIBSection(screen, ref info, 0, out var pixels, IntPtr.Zero, 0);
        try
        {
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero)
            {
                return null;
            }

            var previous = SelectObject(memory, bitmap);
            var copied = BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, SrcCopy);
            _ = GdiFlush();
            SelectObject(memory, previous);
            return copied ? new ScreenPatch(gpu, area.Width, area.Height, pixels) : null;
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memory);
            _ = ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public void Dispose()
    {
        View.Dispose();
        _texture.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant, FirstColor;
    }
}
