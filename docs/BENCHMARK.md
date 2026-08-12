# Benchmark methodology

[한국어](BENCHMARK.ko.md) · [README](../README.md)

This document defines what the benchmark measures and what must be recorded
before comparing results. The implementation is the authority if this document
and the code ever disagree.

## Scope

The benchmark compares offscreen rendering paths. It is designed to answer
focused questions about completed rendering work and CPU readback; it does not
measure a window, swapchain presentation, input latency, or a complete UI
framework.

All render targets and renderer objects are reused during a timed block. Image
encoding, PNG file I/O, pixel comparison, resource creation, and cold
initialization are outside per-frame timing. Cold ProGPU and Skia D3D12
initialization are timed and printed separately.

## Workload and sample matrix

| Mode | Output and scene | Warmup | Timed samples |
| --- | --- | --- | --- |
| default | 587x373 RGBA8, six changing bars | 30 frames per render path, then one untimed ProGPU readback | ProGPU completed render 1,000; ProGPU render + readback 250; Skia CPU draw 10,000; Skia CPU draw + managed copy 1,000; Skia D3D12 draw 1,000 |
| `--complex` | 1920x1080 RGBA8, 5,283 rectangles | 30 frames per render path | ProGPU retained 1,000; ProGPU invalidated 100; Skia CPU redraw 500; Skia D3D12 redraw 500 |
| `--extreme` | 3840x2160 RGBA8, 7,683 rectangles including 2,400 large translucent layers | 3 frames for all paths plus 27 additional Skia D3D12 frames | ProGPU retained 200; ProGPU invalidated 10; Skia CPU redraw 10; Skia D3D12 redraw 200 |

The complex retained case calls render without invalidating the existing visual.
The invalidated case changes the animation frame and invalidates the visual on
every sample. Skia CPU and D3D12 paths redraw every primitive for each sample.

## Timing boundaries

| Printed path | Included in each sample | Excluded |
| --- | --- | --- |
| ProGPU completed/retained/invalidated | scene update or reuse, offscreen render submission, `WaitIdle()` | texture readback, comparison, PNG encoding, presentation |
| ProGPU render + RGBA readback | scene update, render submission, synchronous `ReadPixels()` into a managed byte array | comparison, PNG encoding, presentation |
| Skia CPU draw | clear, all draw calls, CPU-surface `Flush()` | managed pixel copy, comparison, PNG encoding |
| Skia CPU draw + managed copy | clear, all draw calls, `Flush()`, copy into a managed byte array | comparison, PNG encoding |
| Skia D3D12 draw | clear, all draw calls, submitted synchronous surface flush | readback, comparison, PNG encoding, presentation |

`WaitIdle()` and the synchronous Skia D3D12 flush make the GPU rows completed-work
measurements rather than submission-only timings. CPU readback is intentionally
reported as a separate path and must not be compared as though it were part of a
GPU-resident frame.

Each timed block performs a full GC before sampling. Individual samples use
`Stopwatch.GetTimestamp()`. The program sorts the samples and prints arithmetic
mean, median, p95, and maximum. It does not calculate confidence intervals or
automatically repeat the process, so process-to-process ranges should state the
number of runs and preserve the raw console output.

## Adapter selection

- ProGPU requests a high-performance WebGPU adapter. The packaged wgpu-native
  build used here aborts when adapter information is queried, so the selected
  ProGPU adapter identity is not independently confirmed.
- Skia D3D12 enumerates DXGI adapters with the high-performance preference,
  skips software adapters, and selects the first adapter that can create a D3D12
  device at feature level 11.0. The selected renderer and dedicated VRAM are
  printed at runtime.

Do not claim that the two APIs used the same physical GPU unless both identities
are independently verified on the tested system.

## Project versions

| Component | Version |
| --- | --- |
| Target framework | `net10.0` |
| ProGPU.Backend | `0.1.0-preview.12` |
| ProGPU.Scene | `0.1.0-preview.12` |
| SkiaSharp | `4.151.1` |
| SkiaSharp.Direct3D.Vortice | `4.148.0` |

There is no `global.json`, so record `dotnet --info` with every result set. Do
not silently combine results after changing the SDK, package versions, operating
system, or GPU driver.

## Current reference environment

The machine was inspected while documenting the summarized README ranges on
2026-08-12:

- AMD Ryzen 9 7950X3D
- NVIDIA GeForce RTX 4060 Ti, 16,380 MiB reported VRAM, driver 576.88
- integrated Radeon graphics also present
- Windows build 26200.8875, x64
- .NET SDK 10.0.110 and .NET runtime 10.0.10

The repository currently contains the summarized ranges, not the raw console
logs from each process. Treat the inspected environment as context rather than
proof that every listed run used exactly that state. The ranges are useful as a
reference, but not as a complete reproducibility record.

## Reproduce and record

Run Release builds from the repository root and avoid other GPU-heavy work:

```powershell
dotnet restore src/GpuDotnetBench/GpuDotnetBench.csproj --configfile NuGet.Config
dotnet build src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-restore
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --complex
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --extreme
```

For a publishable comparison, retain the unedited console output for every run
and record:

- date and run count;
- CPU, all installed GPUs, and the selected Skia renderer;
- operating-system build and GPU driver;
- `dotnet --info` and resolved package versions;
- power mode, thermal state, and notable background GPU activity;
- mode, dimensions, frame counts, and output directory;
- mean, median, p95, maximum, pixel-difference metrics, and any outliers;
- whether presentation or readback was included.

Generated images belong under `rendered/` and are ignored by Git. Inspect the
side-by-side images and pixel-difference output before accepting a performance
comparison; faster output is not useful if the rendered content is wrong.

## Interpretation limits

- This is a synthetic microbenchmark, not an application trace.
- GPU-resident rows exclude presentation and readback.
- The CPU and GPU paths exercise different renderer implementations and may
  rasterize edges or alpha differently; pixel metrics expose differences but do
  not establish perceptual equivalence by themselves.
- The sample counts differ by path and workload, especially in extreme mode.
- A single machine and a summarized range do not establish broad hardware
  performance.
- The extreme workload is deliberately pathological and should not be treated
  as a normal UI composition model.
