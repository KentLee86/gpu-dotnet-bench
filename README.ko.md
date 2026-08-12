# GPU .NET 벤치마크

ProGPU 0.1.0-preview.12/WebGPU와 SkiaSharp 4.151.1 및 Direct3D 12 백엔드를
비교하는 독립 .NET 10 벤치마크 모음입니다. 선택적인 CeTZ 대 Skia 테스트는
외부에서 빌드한 `cetz_renderer.dll`을 로드하며, 렌더러 구현 자체는 별도
저장소에 유지합니다.

## 테스트 구성

- 기본: 587x373 크기의 6개 바 그래프. GPU 완료 렌더, 동기 RGBA 리드백,
  Skia CPU 그리기·복사, Skia D3D12 렌더를 각각 측정합니다.
- `--complex`: 사각형 5,283개로 만든 1920x1080 대시보드. GPU에 남아 있는
  ProGPU 유지 장면, 전체 무효화, Skia D3D12 전체 재그리기를 비교합니다.
- `--extreme`: 넓은 반투명 레이어 2,400개를 포함한 사각형 7,683개의
  3840x2160 합성·fill-rate 스트레스 테스트입니다.

GPU 측정은 모두 동기 완료 대기를 포함합니다. GPU 상주 결과에는 CPU 리드백과
화면 표시를 포함하지 않으며, 리드백은 별도로 측정합니다. 따라서 실제 스왑체인
표시 성능 테스트는 아닙니다.

## 빌드와 실행

```powershell
dotnet restore src/GpuDotnetBench/GpuDotnetBench.csproj --configfile NuGet.Config
dotnet build src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-restore

dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --complex
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --extreme
```

모드 뒤에 출력 디렉터리를 지정할 수 있으며, 기본 비교 PNG는 `rendered/` 아래에
생성됩니다.

## CeTZ 대 Skia CPU 비교

`src/CetzVsSkia`는 CeTZ 렌더러 저장소에서 옮긴 비교 프로젝트입니다. 동일한
587x373 매개변수 바 그래프를 CeTZ 네이티브 ABI와 SkiaSharp CPU 래스터로
렌더링하고 RGBA 버퍼를 비교한 뒤 두 프레임과 좌우 비교 PNG를 저장합니다.
자체적인 최소 ABI v1 로더가 있어 렌더러 저장소의 .NET 스모크 프로젝트를
참조하지 않습니다.

먼저 렌더러 저장소에서 `cetz_renderer.dll`을 빌드한 다음 Typst 프로젝트 루트,
DLL, 선택적인 출력 폴더를 전달합니다.

```powershell
dotnet restore src/CetzVsSkia/CetzVsSkia.csproj --configfile NuGet.Config
dotnet build src/CetzVsSkia/CetzVsSkia.csproj -c Release --no-restore
dotnet run --project src/CetzVsSkia/CetzVsSkia.csproj -c Release --no-build -- `
  C:/Users/Administrator/repos/cetz-renderer `
  C:/Users/Administrator/repos/cetz-renderer/target/release/cetz_renderer.dll `
  rendered/cetz-vs-skia
```

렌더러 작업 트리에서 옮긴 과거 비교 이미지는 Git에서 제외되는
`rendered/reference/` 아래에 보관합니다.

## 기준 측정 결과

기준 장비는 Ryzen 9 7950X3D와 NVIDIA GeForce RTX 4060 Ti이며 내장 Radeon도
존재합니다. Skia D3D12는 DXGI 고성능 우선순위로 RTX 4060 Ti를 명시 선택합니다.
ProGPU는 WebGPU 고성능 어댑터를 요청하지만 포함된 wgpu-native의 어댑터 정보
조회가 프로세스를 중단시키므로 실제 선택된 이름은 별도로 단정하지 않습니다.

| 작업과 완료 경로 | 프레임당 평균 | 결과 |
| --- | ---: | --- |
| 작은 그래프 ProGPU GPU 상주 | 0.149-0.161 ms | 이 크기에서는 비슷함 |
| 작은 그래프 Skia D3D12 | 0.179-0.244 ms | 중앙값 0.179-0.184 ms |
| Full HD ProGPU 유지 장면 | 1.341-1.524 ms | Skia GPU보다 3.2-3.7배 빠름 |
| Full HD ProGPU 전체 무효화 | 1.911-2.018 ms | Skia GPU보다 2.4-2.6배 빠름 |
| Full HD Skia D3D12 전체 재그리기 | 4.890-4.924 ms | 기준 |
| 4K 극단 ProGPU 유지 장면 | 14.20-14.28 ms | fill-rate 제한 |
| 4K 극단 ProGPU 전체 무효화 | 13.89-14.52 ms | fill-rate 제한 |
| 4K 극단 Skia D3D12 | 11.13-11.43 ms | 1.24-1.30배 빠름 |

작은 그래프를 CPU RGBA로 읽는 경로는 ProGPU가 3.885-4.263 ms, Skia CPU
그리기와 관리 배열 복사가 0.304-0.323 ms였습니다. 4K 극단 테스트의 Skia GPU
중앙값은 10.07-10.27 ms, p95는 10.81-11.02 ms였으며 각 프로세스에서 한 번씩
68-70 ms 최대 스파이크가 있었습니다. 같은 조건의 Skia CPU는 1,273-1,311
ms였습니다.

결과는 보편적인 승자가 아니라 작업별 전환점을 보여 줍니다. 작은 컨트롤은 GPU
백엔드를 정당화하기 어렵고, 유지되는 고밀도 UI는 ProGPU가 유리했으며, 과도한
반투명 fill-rate 조건에서는 Skia D3D12가 더 빨랐습니다. 실제 제품 선택에는 실제
장면과 화면 표시 경로를 추가로 측정해야 합니다.
