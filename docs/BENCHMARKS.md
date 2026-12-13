# GalaxyLiveSubtitle v1.1.0 Performance & Codebase Benchmarks

> 측정 환경: Windows x64, .NET `11.0.101` (`net11.0`, `Release` 빌드, 3회 워밍업 후 7회 중앙값)
> 비교 대상: v1.0.0 기준선(Before) vs v1.1.0 Slice S1 리팩터링 및 실측 매니페스트 교체 후(After)

## 1. 핵심 파이프라인 처리 성능

| 항목 | 측정 조건 | Before (v1.0.0) | After (v1.1.0 S1) | 변화 |
| --- | --- | ---: | ---: | --- |
| 오디오 리샘플링 + Seek/RMS 탐지 | 48kHz Stereo PCM16 60초 (2,880,000 프레임, 11.52 MB, 20ms × 3,000 청크) | **6.669 ms** | **5.008 ms** | **-24.9%** (1.33x, 추후 S2 SIMD 최적화 기준선) |
| 오디오 파이프라인 처리량 | 위 동일 조건 | **1,727.50 MB/s** (1,647.47 MiB/s) | **2,300.55 MB/s** (2,193.97 MiB/s) | **+33.2%** (실시간 0.192 MB/s 대비 ~11,982x) |
| 매니페스트 파싱 (`ModelManifestParser.Parse`) | 기본 내장 매니페스트 1,000회 반복 | **56.999 ms** (4개 모델, 수제 DOM + Regex) | **34.163 ms** (6개 모델, `CoreJsonContext` SG + `Convert.FromHexString`) | **-40.1% 총시간** (모델당 **~2.50x 고속화**) |

## 2. 코드베이스 규모 (`src/` + `tests/` `.cs` 파일)

| 지표 | Before (v1.0.0) | After (v1.1.0 S1) | 변화량 |
| --- | ---: | ---: | ---: |
| `.cs` 파일 수 | 54 | 60 | +6 (공용 모듈 `CoreJsonContext`, `AtomicFileStore`, `TestSupport/*` 5종 신설 / `ManualTimeProvider.cs` 삭제) |
| 총 `.cs` 줄 수 | **11,482** | **10,984** | **-498줄 (-4.3%)** |
| `ModelManifestParser.cs` 줄 수 | 322 | **147** | **-175줄 (-54.3%)** |
| `ModelDownloadManager.cs` + `SafModelImporter.cs` | 397 (251 + 146) | **192** (130 + 62) | **-205줄 (-51.6%)** |
| `ManualTimeProvider.cs` | 166 | **0** (삭제 → `FakeTimeProvider`) | **-166줄 (-100%)** |
| 단위 테스트 수 | 156 (실패 0, 스킵 0) | **156** (실패 0, 스킵 0) | 계약 100% 유지 |

## 3. Android 네이티브 `.so` 번들링 검증 (`GalaxyLiveSubtitle.Android`, `net11.0-android`)
- 중복 `<AndroidAsset ... models_manifest.json />` 제거 후 `Debug` APK `lib/arm64-v8a/` 확인:
  - `org.k2fsa.sherpa.onnx`: `libonnxruntime.so`, `libsherpa-onnx-c-api.so` 유지 확인
  - `LLamaSharp.Backend.Cpu.Android`: `libllama.so`, `libggml.so`, `libggml-base.so`, `libggml-cpu.so`, `libmtmd.so` 유지 확인
