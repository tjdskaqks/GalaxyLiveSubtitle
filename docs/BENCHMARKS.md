# GalaxyLiveSubtitle v1.1.0 Performance & Codebase Benchmarks

> 측정 환경: Windows x64 (`AVX2=True, SSE2=True`), .NET `11.0.101` (`net11.0`, `Release` 빌드, 3회 워밍업 후 7회 중앙값; 스트리밍 TTFT는 1회 워밍업 후 5회 중앙값)
> 비교 대상: **v1.0.0 기준선** → **v1.1.0 Slice S1** (리팩터링/SG 매니페스트) → **v1.1.0 Slice S2** (SIMD 오디오, LRU 번역 캐시, `BatchedExecutor + Conversation.Fork()` KV 프리픽스 스트리밍)

## 1. 핵심 파이프라인 처리 성능 (Before vs After)

| 항목 | 측정 조건 | Before (v1.0.0) | S1 기준선 (v1.1.0 S1) | After (v1.1.0 S2) | 개선 배수 / 변화 |
| --- | --- | ---: | ---: | ---: | --- |
| **(1) 오디오 리샘플링 + Seek/RMS 탐지** | 48kHz Stereo PCM16 60초 (2,880,000 프레임, 11.52 MB, 20ms × 3,000 청크) | **6.669 ms** (`1,727.50 MB/s`) | **5.008 ms** (`2,300.55 MB/s`) | **3.530 ms** (`3,263.73 MB/s`, `3,112.54 MiB/s`) | v1.0.0 대비 **1.89x (-47.1%)**, S1 대비 **1.42x (-29.5%)**, 실시간(0.192 MB/s) 대비 **~16,999x** |
| **(2a) 반복 번역 `TranslationLruCache` 직접 조회** | 정규화 키 조회 100,000회 평균 vs 시뮬레이션 LLM(100 ms) | 100.000 ms (매 발화 LLM 호출) | 100.000 ms (캐시 없음) | **0.000172 ms** (`0.172 µs`) | **~580,252x 가속** (100x+ 목표 초과) |
| **(2b) 반복 번역 E2E `SubtitleOrchestrator` 캐시 히트** | VAD → STT → 정규화 LRU 히트 → 컨텍스트 갱신 → UI Sink 발행 (500회 평균) vs 100 ms LLM | 100.000 ms (MT 1회/발화) | 100.000 ms (MT 1회/발화) | **0.00790 ms** (`7.90 µs`, MT 호출 0회) | **~12,662x 가속** (100x+ 목표 초과, 0ms 즉시 번역 출력) |
| **(3a) `BatchedExecutor + Conversation.Fork()` KV 프리픽스 공유** | `SlidingWindowTranslationContext` 기본 템플릿 분할 (`LlamaPromptSplitter`) | 매 턴 전체 프롬프트 재프리필 (0% 재사용) | 매 턴 전체 프롬프트 재프리필 (0% 재사용) | 1턴 **67.3%** (`206/306 chars`), 2턴 **56.4%** (`206/365 chars`) 100% 바이트 동일 KV 1회 프리필 고정 | 턴당 시스템 프리픽스 재연산 제거 (`Splitter` `0.160 µs/call`, `StreamingAntiPromptFilter` `0.774 µs/발화`) |
| **(3b) `IAsyncEnumerable<string>` 토큰 스트리밍 TTFT** | 6토큰 × 40ms/tok 한국어 자막 (전체 프리필 80ms vs KV-Fork 접미사 프리필 24ms) | **373.9 ms** (전체 문장 완료 후 1회 출력) | **373.9 ms** (비스트리밍) | **76.9 ms** TTFT (전체 완료 `310.9 ms`) | **4.86x TTFT 단축** (결정론적 `FakeTimeProvider` 6토큰 순수 디코드 기준 `240.0 ms → 40.0 ms`, **6.00x 단축**) |
| **(4) 매니페스트 파싱 (`ModelManifestParser.Parse`)** | 기본 내장 매니페스트 1,000회 반복 | **56.999 ms** (4개 모델, 수제 DOM + Regex) | **34.163 ms** (6개 모델, `CoreJsonContext` SG + `Convert.FromHexString`) | **37.668 ms** (S1 SG 코드 유지, 회귀 없음) | v1.0.0 대비 총시간 **-33.9% ~ -40.1%** (모델당 **~2.27x ~ 2.50x 고속화**) |

### S2 적용 최적화 상세
1. **100% Safe 하드웨어 SIMD 오디오 파이프라인** (`AudioResampler`, `SeekDiscontinuityDetector`, `AudioCaptureChannelProducer`):
   - `AllowUnsafeBlocks` 없이 `Vector256`/`Vector128` (`Avx2.MultiplyAddAdjacent` / `Sse2.MultiplyAddAdjacent` / ARM64 `AdvSimd.AddPairwiseWidening`) 및 `Sse.Shuffle` 기반 3-tap 안티앨리어싱 FIR 데시메이션, `TensorPrimitives.SumOfSquares`/`Clamp`/`Sum` 적용.
   - `AudioCaptureChannelProducer` Little-Endian 제로카피 `MemoryMarshal.Cast<byte, short>` 경로 및 `SherpaOnnxVadEngine` 재사용 `_vadWindow` 버퍼(프레임당 힙 할당 제거, `NumThreads = 1`), `SherpaOnnxSenseVoiceSttEngine` `NumThreads = 2` 튜닝.
2. **O(1) 바운디드 LRU 번역 캐시** (`TranslationLruCache` + `SubtitleOrchestrator`):
   - .NET 11 BCL `OrderedDictionary<string, string>` + `Lock` 기반(외부 의존성 0개), 대소문자/공백/말미 문장부호 정규화, 모델 핫스왑 시 자동 캐시 무효화.
3. **KV 프리픽스 공유 + 토큰 스트리밍 번역** (`LlamaSharpTranslationEngine` + `SubtitleOrchestrator` + `OverlayWindowManager`):
   - LLamaSharp `0.30.0` `BatchedExecutor` + `Conversation.Fork()`로 불변 시스템 프리픽스를 최초 1회만 KV 프리필하고 발화별 자식 `Conversation`을 zero-copy 분기 후 `finally`에서 즉시 `Dispose()`(KV 슬롯 누수 0%).
   - `GreedySamplingPipeline` + `StreamingTokenDecoder` + `StreamingAntiPromptFilter`로 한글 멀티바이트 UTF-8 깨짐 없이 `IAsyncEnumerable<string>` 스트리밍, `SubtitleOrchestrator` 35ms UI 쓰로틀과 `OverlayWindowManager` `SubtitleStage.StreamingTranslation` 실시간 표시 연동.

## 2. 코드베이스 규모 (`src/` + `tests/` `.cs` 파일)

| 지표 | Before (v1.0.0) | S1 (v1.1.0 S1) | After (v1.1.0 S2) | 변화량 (vs S1 / v1.0.0) |
| --- | ---: | ---: | ---: | --- |
| `.cs` 파일 수 | 54 | 60 | **63** | +3 (`TranslationLruCache`, `TranslationLruCacheTests`, `PipelinePerformanceBenchmarkTests`) |
| 총 `.cs` 줄 수 | 11,482 | 10,984 | **12,421** | +1,437줄 (SIMD/BatchedExecutor/LRU/벤치마크 테스트 추가) |
| `ModelManifestParser.cs` 줄 수 | 322 | 147 | **147** | v1.0.0 대비 -175줄 (-54.3%) 유지 |
| `ModelDownloadManager.cs` + `SafModelImporter.cs` | 397 (251 + 146) | 192 (130 + 62) | **192** (130 + 62) | v1.0.0 대비 -205줄 (-51.6%) 유지 |
| `ManualTimeProvider.cs` | 166 | 0 | **0** | 삭제 유지 (`FakeTimeProvider`) |
| 단위 테스트 수 | 156 (실패 0, 스킵 0) | 156 (실패 0, 스킵 0) | **188** (실패 0, 스킵 0) | **+32개** S2 기능·스트리밍·LRU·SIMD·성능 검증 테스트 추가 |

## 3. Android 네이티브 `.so` 번들링 & 빌드 검증 (`GalaxyLiveSubtitle.Android`, `net11.0-android`)
- `dotnet build GalaxyLiveSubtitle.sln -c Debug --nologo`: Core + Android APK + Tests **오류 0개, C# 코드 경고 0개** 확인(`OverlayWindowManager.cs` `SubtitleStage.StreamingTranslation` 분기 포함).
- `Debug` APK `lib/arm64-v8a/` 유지 확인:
  - `org.k2fsa.sherpa.onnx`: `libonnxruntime.so`, `libsherpa-onnx-c-api.so`
  - `LLamaSharp.Backend.Cpu.Android`: `libllama.so`, `libggml.so`, `libggml-base.so`, `libggml-cpu.so`, `libmtmd.so`
