# GPU .NET Bench

A standalone .NET 10 benchmark suite comparing ProGPU 0.1.0-preview.12/WebGPU
with SkiaSharp 4.151.1, including SkiaSharp's Direct3D 12 backend. An optional
CeTZ-versus-Skia probe loads an externally built `cetz_renderer.dll`; the
renderer implementation remains in its own repository.

## Workloads

- Default: a 587x373 six-bar graph. It measures completed GPU rendering,
  synchronous RGBA readback, Skia CPU drawing/copying, and Skia D3D12 rendering.
- `--complex`: a 1920x1080 dashboard with 5,283 rectangles. It compares a
  retained ProGPU scene, complete ProGPU invalidation, and complete Skia D3D12
  redraw while the render targets remain GPU-resident.
- `--extreme`: a deliberately pathological 3840x2160 fill-rate/compositing case
  with 7,683 rectangles, including 2,400 large translucent layers.

All timed GPU paths wait synchronously for GPU completion. GPU-resident rows
exclude readback and presentation; readback is reported separately. This is an
offscreen benchmark, not a swapchain presentation benchmark.

## Build and run

```powershell
dotnet restore src/GpuDotnetBench/GpuDotnetBench.csproj --configfile NuGet.Config
dotnet build src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-restore

dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --complex
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --extreme
```

An optional output directory may follow the mode. Generated comparison PNGs go
under `rendered/` by default.

## CeTZ versus Skia CPU probe

`src/CetzVsSkia` contains the comparison moved out of the CeTZ renderer
repository. It renders the same parameterized 587x373 bar graph through the
CeTZ native ABI and SkiaSharp CPU raster, compares their RGBA buffers, and saves
both frames plus a side-by-side PNG. The benchmark has its own minimal ABI v1
loader and does not reference the renderer repository's .NET smoke project.

Build `cetz_renderer.dll` in the renderer repository first, then provide the
Typst project root, DLL, and optional output directory:

```powershell
dotnet restore src/CetzVsSkia/CetzVsSkia.csproj --configfile NuGet.Config
dotnet build src/CetzVsSkia/CetzVsSkia.csproj -c Release --no-restore
dotnet run --project src/CetzVsSkia/CetzVsSkia.csproj -c Release --no-build -- `
  C:/Users/Administrator/repos/cetz-renderer `
  C:/Users/Administrator/repos/cetz-renderer/target/release/cetz_renderer.dll `
  rendered/cetz-vs-skia
```

Historical comparison images moved from the renderer worktree are kept under
the ignored `rendered/reference/` directory.

## Reference results

The reference machine used a Ryzen 9 7950X3D and NVIDIA GeForce RTX 4060 Ti,
with integrated Radeon graphics also present. Skia D3D12 explicitly selects the
RTX 4060 Ti using DXGI's high-performance preference. ProGPU requests a
high-performance WebGPU adapter; its packaged wgpu-native build aborts if the
adapter-info query is called, so its exact adapter name was not independently
queried.

| Workload and completed path | Average per frame | Result |
| --- | ---: | --- |
| Small ProGPU GPU-resident | 0.149-0.161 ms | Comparable at this size |
| Small Skia D3D12 | 0.179-0.244 ms | 0.179-0.184 ms median |
| Full HD ProGPU retained | 1.341-1.524 ms | 3.2-3.7x faster than Skia GPU |
| Full HD ProGPU full invalidation | 1.911-2.018 ms | 2.4-2.6x faster than Skia GPU |
| Full HD Skia D3D12 full redraw | 4.890-4.924 ms | Baseline |
| 4K extreme ProGPU retained | 14.20-14.28 ms | Fill-rate limited |
| 4K extreme ProGPU invalidated | 13.89-14.52 ms | Fill-rate limited |
| 4K extreme Skia D3D12 | 11.13-11.43 ms | 1.24-1.30x faster |

For the small CPU-readable path, ProGPU render plus synchronous RGBA readback
took 3.885-4.263 ms, while Skia CPU draw plus managed copy took 0.304-0.323 ms.
For the 4K extreme case, Skia GPU medians were 10.07-10.27 ms and p95 values
were 10.81-11.02 ms, with one 68-70 ms maximum spike per measured process. Skia
CPU took 1,273-1,311 ms there.

These measurements show workload crossover rather than a universal winner:
small controls do not justify a GPU backend on latency alone, retained dense UI
can favor ProGPU, and an extreme translucent fill-rate workload favored Skia
D3D12. A production decision still needs the application's real presentation
path and scene.
