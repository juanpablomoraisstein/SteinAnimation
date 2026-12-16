using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace SteinAnimation.Platform.Gpu;

/// <summary>Direct3D device, compositor and shaders shared by the surfaces of one render thread.</summary>
public sealed class GpuDevice : IDisposable
{
    private GpuDevice(ID3D11Device device, ID3D11DeviceContext context)
    {
        Device = device;
        Context = context;
        using (var multithread = device.QueryInterface<ID3D11Multithread>())
        {
            multithread.SetMultithreadProtected(true); // Windows.Graphics.Capture also uses this device.
        }

        Dxgi = device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(Dxgi.NativePointer, out var inspectable));
        try
        {
            WinRt = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            Marshal.Release(inspectable);
        }

        using (var adapter = Dxgi.GetAdapter())
        {
            Factory = adapter.GetParent<IDXGIFactory2>();
        }

        Composition = DComp.DCompositionCreateDevice<IDCompositionDevice>(Dxgi);
        (GenieVertex, GeniePixel) = Compile(Shaders.Genie);
        (IconVertex, IconPixel) = Compile(Shaders.Icon);
        (var patchVertex, PatchPixel) = Compile(Shaders.Patch);
        patchVertex.Dispose();
        Constants = device.CreateBuffer(new BufferDescription(256, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        Anisotropic = device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.Anisotropic,
            MaxAnisotropy = 16,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            MaxLOD = float.MaxValue,
        });
        PremultipliedBlend = device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha));
        NoCull = device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid));
    }

    /// <summary>False after a driver reset or GPU switch: dispose it and create a new device.</summary>
    public bool IsHealthy => Device.DeviceRemovedReason.Success;

    internal ID3D11Device Device { get; }

    internal ID3D11DeviceContext Context { get; }

    internal IDXGIDevice Dxgi { get; }

    internal IDXGIFactory2 Factory { get; }

    internal IDirect3DDevice WinRt { get; }

    internal IDCompositionDevice Composition { get; }

    internal ID3D11VertexShader GenieVertex { get; }

    internal ID3D11PixelShader GeniePixel { get; }

    internal ID3D11VertexShader IconVertex { get; }

    internal ID3D11PixelShader IconPixel { get; }

    internal ID3D11PixelShader PatchPixel { get; }

    private ID3D11Buffer Constants { get; }

    private ID3D11SamplerState Anisotropic { get; }

    private ID3D11BlendState PremultipliedBlend { get; }

    private ID3D11RasterizerState NoCull { get; }

    /// <summary>Creates a hardware device, or returns null when this PC cannot run the GPU renderer.</summary>
    public static GpuDevice? TryCreate(out string? error)
    {
        error = null;
        try
        {
            if (!WindowCapture.IsSupported)
            {
                error = "window capture is not supported on this Windows version";
                return null;
            }

            D3D11.D3D11CreateDevice(
                (IDXGIAdapter?)null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
                new[] { FeatureLevel.Level_11_0 }, out ID3D11Device? device, out ID3D11DeviceContext? context).CheckError();
            return new GpuDevice(device!, context!);
        }
        catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException or COMException or InvalidOperationException or DllNotFoundException)
        {
            error = ex.Message;
            return null;
        }
    }

    public void Dispose()
    {
        NoCull.Dispose();
        PremultipliedBlend.Dispose();
        Anisotropic.Dispose();
        Constants.Dispose();
        PatchPixel.Dispose();
        IconPixel.Dispose();
        IconVertex.Dispose();
        GeniePixel.Dispose();
        GenieVertex.Dispose();
        Composition.Dispose();
        WinRt.Dispose();
        Factory.Dispose();
        Dxgi.Dispose();
        Context.ClearState();
        Context.Flush();
        Context.Dispose();
        Device.Dispose();
    }

    internal unsafe void SetConstants<T>(in T value)
        where T : unmanaged
    {
        var map = Context.Map(Constants, MapMode.WriteDiscard);
        *(T*)map.DataPointer = value;
        Context.Unmap(Constants, 0);
    }

    internal void Bind(ID3D11RenderTargetView target, int width, int height, ID3D11VertexShader vertex, ID3D11PixelShader pixel, ID3D11ShaderResourceView texture, PrimitiveTopology topology)
    {
        Context.OMSetRenderTargets(target);
        Context.RSSetViewport(new Viewport(0, 0, width, height));
        Context.RSSetState(NoCull);
        Context.OMSetBlendState(PremultipliedBlend);
        Context.IASetInputLayout(null);
        Context.IASetPrimitiveTopology(topology);
        Context.VSSetShader(vertex);
        Context.VSSetConstantBuffer(0, Constants);
        Context.PSSetShader(pixel);
        Context.PSSetConstantBuffer(0, Constants);
        Context.PSSetShaderResource(0, texture);
        Context.PSSetSampler(0, Anisotropic);
        Context.VSSetShaderResource(0, texture);
        Context.VSSetSampler(0, Anisotropic);
    }

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    private (ID3D11VertexShader Vertex, ID3D11PixelShader Pixel) Compile(string source)
    {
        var vs = Compiler.Compile(source, "VS", "stein.hlsl", "vs_5_0", ShaderFlags.OptimizationLevel3);
        var ps = Compiler.Compile(source, "PS", "stein.hlsl", "ps_5_0", ShaderFlags.OptimizationLevel3);
        return (Device.CreateVertexShader(vs.Span), Device.CreatePixelShader(ps.Span));
    }
}
