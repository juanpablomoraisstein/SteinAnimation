using SteinAnimation.Core.Dock;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace SteinAnimation.Platform.Gpu;

/// <summary>An application icon in video memory, with mipmaps for smooth scaling.</summary>
public sealed class IconTexture : IDisposable
{
    private readonly ID3D11Texture2D _texture;

    public IconTexture(GpuDevice gpu, IconArt art)
    {
        ArgumentNullException.ThrowIfNull(gpu);
        ArgumentNullException.ThrowIfNull(art);
        Size = art.Size;
        _texture = gpu.Device.CreateTexture2D(new Texture2DDescription(
            Format.B8G8R8A8_UNorm, (uint)art.Size, (uint)art.Size, 1, 0,
            BindFlags.ShaderResource | BindFlags.RenderTarget, miscFlags: ResourceOptionFlags.GenerateMips));
        gpu.Context.UpdateSubresource(art.Pixels, _texture, 0, (uint)(art.Size * 4));
        View = gpu.Device.CreateShaderResourceView(_texture);
        gpu.Context.GenerateMips(View);
    }

    public int Size { get; }

    internal ID3D11ShaderResourceView View { get; }

    public void Dispose()
    {
        View.Dispose();
        _texture.Dispose();
    }
}
