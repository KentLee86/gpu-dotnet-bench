using System.Runtime.InteropServices;
using SkiaSharp;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;
using static Vortice.Direct3D12.D3D12;
using static Vortice.DXGI.DXGI;

namespace GpuDotnetBench;

internal sealed class SkiaGpuRenderer : IDisposable
{
    private readonly IDXGIFactory6 _factory;
    private readonly IDXGIAdapter1 _adapter;
    private readonly ID3D12Device2 _device;
    private readonly ID3D12CommandQueue _queue;
    private readonly GRVorticeD3DBackendContext _backendContext;
    private readonly GRContext _context;
    private readonly SKSurface _surface;
    private readonly SKImageInfo _imageInfo;
    private bool _disposed;

    public SkiaGpuRenderer(int width, int height)
    {
        _factory = CreateDXGIFactory2<IDXGIFactory6>(debug: false);
        _adapter = SelectHighPerformanceHardwareAdapter(_factory);
        var description = _adapter.Description1;
        Renderer = description.Description;
        DedicatedVideoMemoryBytes = (long)description.DedicatedVideoMemory;

        _device = D3D12CreateDevice<ID3D12Device2>(_adapter, FeatureLevel.Level_11_0);
        _queue = _device.CreateCommandQueue(new CommandQueueDescription(CommandListType.Direct));
        _backendContext = new GRVorticeD3DBackendContext
        {
            Adapter = _adapter,
            Device = _device,
            Queue = _queue,
        };
        _context = GRContext.CreateDirect3D(_backendContext)
            ?? throw new InvalidOperationException("SkiaSharp could not create a Direct3D 12 GRContext.");
        _imageInfo = new SKImageInfo(
            width,
            height,
            SKColorType.Rgba8888,
            SKAlphaType.Premul,
            SKColorSpace.CreateSrgb());
        _surface = SKSurface.Create(_context, budgeted: true, _imageInfo)
            ?? throw new InvalidOperationException("SkiaSharp could not create a Direct3D GPU surface.");
    }

    public SKCanvas Canvas => _surface.Canvas;

    public string Renderer { get; }

    public long DedicatedVideoMemoryBytes { get; }

    public void FlushAndWait()
    {
        _surface.Flush(submit: true, synchronous: true);
    }

    public byte[] ReadPixels()
    {
        using var bitmap = new SKBitmap(_imageInfo);
        if (!_surface.ReadPixels(_imageInfo, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
        {
            throw new InvalidOperationException("SkiaSharp Direct3D surface readback failed.");
        }
        var bytes = new byte[_imageInfo.BytesSize];
        Marshal.Copy(bitmap.GetPixels(), bytes, 0, bytes.Length);
        return bytes;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _surface.Dispose();
        _context.Dispose();
        _backendContext.Dispose();
        _queue.Dispose();
        _device.Dispose();
        _adapter.Dispose();
        _factory.Dispose();
    }

    private static IDXGIAdapter1 SelectHighPerformanceHardwareAdapter(IDXGIFactory6 factory)
    {
        for (var index = 0; ; index++)
        {
            var result = factory.EnumAdapterByGpuPreference(
                index,
                GpuPreference.HighPerformance,
                out IDXGIAdapter1? adapter);
            if (result.Failure)
            {
                break;
            }
            if (adapter is null)
            {
                continue;
            }
            if ((adapter.Description1.Flags & AdapterFlags.Software) != 0)
            {
                adapter.Dispose();
                continue;
            }
            if (D3D12CreateDevice<ID3D12Device>(
                    adapter,
                    FeatureLevel.Level_11_0,
                    out var testDevice).Success)
            {
                testDevice?.Dispose();
                return adapter;
            }
            adapter.Dispose();
        }
        throw new InvalidOperationException("No hardware Direct3D 12 adapter was available for SkiaSharp.");
    }
}
