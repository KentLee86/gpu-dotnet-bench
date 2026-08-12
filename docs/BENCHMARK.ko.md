# 벤치마크 방법

[English](BENCHMARK.md) · [README](../README.ko.md)

이 문서는 벤치마크가 무엇을 측정하는지와 결과 비교 전에 무엇을 기록해야 하는지
정의합니다. 문서와 코드가 달라지면 구현을 기준으로 판단합니다.

## 범위

이 벤치는 오프스크린 렌더링 경로를 비교합니다. 완료된 렌더링 작업과 CPU
리드백을 좁게 비교하기 위한 것이며 창, 스왑체인 표시, 입력 지연 또는 전체 UI
프레임워크를 측정하지 않습니다.

측정 블록에서는 렌더 타깃과 렌더러 객체를 재사용합니다. 이미지 인코딩, PNG 파일
쓰기, 픽셀 비교, 리소스 생성, 콜드 초기화는 프레임 측정에서 제외합니다. ProGPU와
Skia D3D12 콜드 초기화 시간은 별도로 측정해 출력합니다.

## 작업 및 표본 구성

| 모드 | 출력과 장면 | 워밍업 | 측정 표본 수 |
| --- | --- | --- | --- |
| 기본 | 587x373 RGBA8, 값이 바뀌는 막대 6개 | 각 렌더 경로 30프레임 후 ProGPU 비측정 리드백 1회 | ProGPU 완료 렌더 1,000; ProGPU 렌더+리드백 250; Skia CPU 그리기 10,000; Skia CPU 그리기+관리 배열 복사 1,000; Skia D3D12 그리기 1,000 |
| `--complex` | 1920x1080 RGBA8, 사각형 5,283개 | 각 렌더 경로 30프레임 | ProGPU 유지 1,000; ProGPU 무효화 100; Skia CPU 재그리기 500; Skia D3D12 재그리기 500 |
| `--extreme` | 3840x2160 RGBA8, 넓은 반투명 레이어 2,400개를 포함한 사각형 7,683개 | 모든 경로 3프레임 및 Skia D3D12 추가 27프레임 | ProGPU 유지 200; ProGPU 무효화 10; Skia CPU 재그리기 10; Skia D3D12 재그리기 200 |

복합 유지 경로는 기존 Visual을 무효화하지 않고 렌더를 호출합니다. 무효화 경로는
매 표본에서 애니메이션 프레임을 바꾸고 Visual을 무효화합니다. Skia CPU와 D3D12
경로는 표본마다 모든 프리미티브를 다시 그립니다.

## 시간 측정 경계

| 출력 경로 | 표본마다 포함 | 제외 |
| --- | --- | --- |
| ProGPU 완료/유지/무효화 | 장면 갱신 또는 재사용, 오프스크린 렌더 제출, `WaitIdle()` | 텍스처 리드백, 비교, PNG 인코딩, 화면 표시 |
| ProGPU 렌더+RGBA 리드백 | 장면 갱신, 렌더 제출, 관리 바이트 배열로 동기 `ReadPixels()` | 비교, PNG 인코딩, 화면 표시 |
| Skia CPU 그리기 | 지우기, 모든 그리기 호출, CPU surface `Flush()` | 관리 배열 복사, 비교, PNG 인코딩 |
| Skia CPU 그리기+관리 배열 복사 | 지우기, 모든 그리기 호출, `Flush()`, 관리 바이트 배열 복사 | 비교, PNG 인코딩 |
| Skia D3D12 그리기 | 지우기, 모든 그리기 호출, 제출을 포함한 동기 surface flush | 리드백, 비교, PNG 인코딩, 화면 표시 |

`WaitIdle()`과 Skia D3D12 동기 flush를 사용하므로 GPU 행은 제출 시간만이 아니라
GPU 작업 완료까지 측정합니다. CPU 리드백은 의도적으로 별도 경로로 표시하며 GPU
상주 프레임에 포함된 것처럼 비교하면 안 됩니다.

각 측정 블록은 표본 수집 전에 전체 GC를 실행합니다. 개별 표본은
`Stopwatch.GetTimestamp()`로 측정하며 정렬 후 산술 평균, 중앙값, p95, 최댓값을
출력합니다. 신뢰 구간 계산과 프로세스 반복은 자동화하지 않으므로, 프로세스 간
범위를 제시할 때는 실행 횟수와 원본 콘솔 출력을 함께 보존해야 합니다.

## 어댑터 선택

- ProGPU는 고성능 WebGPU 어댑터를 요청합니다. 현재 포함된 wgpu-native는 어댑터
  정보 조회 시 프로세스를 중단하므로 선택된 ProGPU 어댑터를 별도로 확인하지
  못했습니다.
- Skia D3D12는 DXGI 고성능 우선순위로 어댑터를 열거하고 소프트웨어 어댑터를
  제외한 뒤 feature level 11.0 D3D12 장치를 생성할 수 있는 첫 어댑터를
  선택합니다. 선택된 렌더러와 전용 VRAM은 실행 시 출력합니다.

두 API가 실제로 같은 GPU를 사용했는지 각각 확인하지 않았다면 같은 물리 GPU를
사용했다고 단정하지 않습니다.

## 프로젝트 버전

| 구성 요소 | 버전 |
| --- | --- |
| 대상 프레임워크 | `net10.0` |
| ProGPU.Backend | `0.1.0-preview.12` |
| ProGPU.Scene | `0.1.0-preview.12` |
| SkiaSharp | `4.151.1` |
| SkiaSharp.Direct3D.Vortice | `4.148.0` |

`global.json`이 없으므로 결과마다 `dotnet --info`를 기록해야 합니다. SDK, 패키지,
운영체제 또는 GPU 드라이버를 바꾼 결과를 표시 없이 합치지 않습니다.

## 현재 기준 환경

README의 요약 범위를 문서화하면서 2026-08-12에 현재 장비를 확인했습니다.

- AMD Ryzen 9 7950X3D
- NVIDIA GeForce RTX 4060 Ti, 보고된 VRAM 16,380 MiB, 드라이버 576.88
- 내장 Radeon 그래픽도 존재
- Windows 빌드 26200.8875, x64
- .NET SDK 10.0.110 및 .NET 런타임 10.0.10

현재 저장소에는 요약 범위만 있고 각 프로세스의 원본 콘솔 로그는 없습니다. 확인한
환경은 모든 실행이 정확히 같은 상태였다는 증거가 아니라 참고 맥락으로 취급해야
합니다. 기준 참고값으로는 유용하지만 완전한 재현 기록은 아닙니다.

## 재현 및 기록

저장소 루트에서 Release 빌드를 실행하고 다른 GPU 부하를 피합니다.

```powershell
dotnet restore src/GpuDotnetBench/GpuDotnetBench.csproj --configfile NuGet.Config
dotnet build src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-restore
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --complex
dotnet run --project src/GpuDotnetBench/GpuDotnetBench.csproj -c Release --no-build -- --extreme
```

공개 가능한 비교 결과에는 각 실행의 수정하지 않은 콘솔 출력을 보존하고 다음을
기록합니다.

- 날짜와 실행 횟수
- CPU, 설치된 모든 GPU, 선택된 Skia 렌더러
- 운영체제 빌드와 GPU 드라이버
- `dotnet --info`와 해석된 패키지 버전
- 전원 모드, 열 상태, 눈에 띄는 백그라운드 GPU 부하
- 모드, 해상도, 프레임 수, 출력 디렉터리
- 평균, 중앙값, p95, 최댓값, 픽셀 차이 지표와 이상치
- 화면 표시 또는 리드백 포함 여부

생성 이미지는 Git에서 제외되는 `rendered/` 아래에 둡니다. 성능 비교를 채택하기
전에 side-by-side 이미지와 픽셀 차이 출력을 확인해야 합니다. 출력이 잘못됐다면
빠른 결과는 의미가 없습니다.

## 해석 한계

- 합성 마이크로벤치이며 실제 애플리케이션 추적이 아닙니다.
- GPU 상주 결과는 화면 표시와 리드백을 제외합니다.
- CPU와 GPU 경로는 서로 다른 렌더러 구현을 사용하므로 가장자리와 알파 처리가
  다를 수 있습니다. 픽셀 지표는 차이를 드러내지만 지각적 동등성을 보장하지
  않습니다.
- 경로와 작업별 표본 수가 다르며 특히 극단 모드의 차이가 큽니다.
- 한 장비와 요약 범위만으로 일반적인 하드웨어 성능을 단정할 수 없습니다.
- 극단 작업은 의도적으로 병적인 조건이며 일반 UI 합성 모델로 해석하면 안 됩니다.
