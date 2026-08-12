# GPU .NET benchmark agent entrypoint

## Mission

Maintain a focused .NET benchmark that compares ProGPU/WebGPU and SkiaSharp
Direct3D 12 for GPU-resident UI rendering. Keep CeTZ and Typst renderer code in
their own repository.

## Rules

- Target .NET 10 because the selected ProGPU preview packages require it.
- Measure completed GPU work, not submission-only latency.
- Keep CPU readback separate from GPU-resident measurements.
- Preserve the simple, complex, and extreme workloads and document hardware,
  package versions, frame counts, and timing boundaries with measured claims.
- Put generated images under `rendered/` and never commit build output.

## Validation

```powershell
dotnet restore src/GpuDotnetBench/GpuDotnetBench.csproj --configfile NuGet.Config
dotnet build src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-restore
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --complex
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --extreme
```
