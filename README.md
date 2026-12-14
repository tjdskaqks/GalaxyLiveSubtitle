<p align="center">
  <img src="docs/assets/hero-banner.png" alt="GalaxyLiveSubtitle Hero Banner" width="100%" />
</p>

<p align="center">
  <img src="docs/assets/app-icon.png" alt="GalaxyLiveSubtitle App Icon" width="84" />
</p>

# GalaxyLiveSubtitle

> **Samsung Galaxy 플래그십을 위한 100% 온디바이스 실시간 동영상·음성 번역 자막 오버레이 앱**  
> 외부 서버 전송 없이 기기 내부에서 즉시 음성을 인식(STT)하고 자연스러운 한국어 자막으로 스트리밍 번역(MT)합니다.

![.NET 11 / C# 14](https://img.shields.io/badge/.NET_11_%2F_C%23_14-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Android ARM64](https://img.shields.io/badge/Android_ARM64-Galaxy_Flagship-3DDC84?style=flat-square&logo=android&logoColor=white)
![100% On-Device](https://img.shields.io/badge/Inference-100%25_On--Device-0A7E8C?style=flat-square)
![297 xUnit Tests Passing](https://img.shields.io/badge/xUnit_Tests-297%2F297_Passing-2EA043?style=flat-square)
![GitHub Release v1.6.0](https://img.shields.io/badge/Release-v1.6.0-1F6FEB?style=flat-square&logo=github)

---

## 핵심 특징 & 경쟁 앱 대비 강점

| 영역 | GalaxyLiveSubtitle v1.6.0 | 일반 클라우드/번역 자막 앱 |
| --- | --- | --- |
| **학술 논문·One UI 기반 모바일 UX** | **CHI '14·Hoober 엄지 도달 존** 기반 **Samsung One UI 4탭 + 하단 고정 동적 CTA 도크**, OLED True Black(`#000000`) Focus Block 카드 & **고대비 다크 모드 스위치**, **원탭 시청 프로필(비밀모드·일본어/일반/릴스/현장 통역)**, **WYSIWYG 라이브 자막 프리뷰**, **시나리오별 추천 5종 원터치 설치·즉시 전환(Hot-Swap)**, `≥48dp` 터치 타깃 & 시맨틱 햅틱 | 끝없는 단일 설정 스크롤, 원시 ML 용어 나열, 회색 비활성 버튼 벽 |
| **자막 HCI & 세로/가로 독립 드래그 오버레이** | **Romero-Ortells (2026) 번역 한국어 상단 계층**, **WCAG 2.2 AAA 스크림/진짜 외곽선 4종 테마**, **9:16 릴스·쇼츠 Safe-Zone** 및 **세로/가로모드 독립 드래그 좌표 저장(`OnConfigurationChanged` 실시간 재계산)**, **미니 버블 자유 드래그**, **BBC §21.5 스트리밍 좌측 정렬 안티지터** & **CHI '23 140ms 페이드 스무딩** | 릴스 좋아요/댓글 버튼과 자막 겹침, 회전 시 자막 위치 깨짐, 토큰 추가마다 좌우 흔들림 |
| **전 언어 초고속 병렬 파이프라인** | **2단계 병렬 오케스트레이션(STT(N+1) ↔ MT(N) 동시 실행)** + **120+ 일상 회화 0ms 즉시 자막(`CommonSubtitlePhraseBank`, 일·영·중)** + **LLamaSharp `FlashAttention`·배치 최적화·동적 토큰 예산·사전 KV 워밍업** + **Zero-Alloc VAD / Zero-Copy STT** + 저지연 VAD 청킹(`200~280ms`) | 순차 블로킹 추론으로 발화 누적 지연, 반복 일상 표현도 매번 LLM 호출 |
| **프라이버시 & 오프라인 추론** | **100% 온디바이스 제로 클라우드 추론** — 오디오·자막 파이프라인에 네트워크(`HttpClient`) 의존성 0개, 비행기 모드에서도 완전 동작 | 오디오·텍스트 외부 서버 전송 필수, 오프라인 동작 불가 또는 과금 제한 |
| **한국어 릴스/BGM 특화 STT·VAD** | **Whisper Large-v3 Turbo INT8** 기본 탑재 + **320ms Pre-Roll 링버퍼**·**250ms 분할 오버랩**·이중 무음 지연 제거로 빠른 구어체·강한 배경음악에서도 앞음절 잘림 없는 자막 인식 | 일반 VAD 절단으로 첫 음절 누락, BGM 환경에서 한국어 인식률 급락 |
| **플러그인 모델 매니저 & Hot-Swap** | 앱 재배포 없이 ≤2GB 최신 모델 **20종**(2026 일본어 전용 `Haas-ja v1.0`·`Parakeet 0.6B JA`·`ReazonSpeech JA-EN`, `Hy-MT 3 1.8B`, `TranslateGemma 4B`, `Kanana-2-o-1.3b` 포함) 다운로드, **Samsung Knox 보안 폴더 SAF 내보내기/일괄 임포트**, **중지 시 활성 모델 즉시 언로드·삭제**, 메모리 안전 **무중단 Hot-Swap**(`Pause → Dispose → Load → Resume`) | 단일 고정 모델 또는 앱 재설치·재시작 필요 |
| **실시간 대본 히스토리 & 내보내기** | 세션 발화 타임라인 자동 누적(`SubtitleHistoryStore`) 및 원터치 **`.srt` / `.txt` 내보내기**(`SubtitleTranscriptExporter`) | 휘발성 자막만 표시, 자막 파일 추출 미지원 |
| **듀얼 오디오 소스 & 비밀모드 상시 최적화** | **원탭 `🔒 비밀모드·일본어` 프로필**(팝업 0회 · 퀵 타일 즉시 시작 · **적응형 스피커 수음 자동 증폭 `MicrophoneAutoGain`**) + Android 14+ 전체화면 `MediaProjectionConfig` + `AudioManager.IsMusicActive` 2.8초 보호 오디오 자동 마이크 폴백 | 단일 앱 잠금으로 플레이어 전환 시 끊김, 비밀모드·DRM 무음 시 원인 파악 불가 |
| **언어 제어 & 다중 표시 모드** | 원본 언어 고정(`Auto`/`En`/`Ja`/`Zh`/`Ko`), 한국어 감지 시 MT 자동 우회(Bypass), **이중(원문+번역) / 번역만 / 원문만** 3모드 | 단순 번역 텍스트 고정 출력, 불필요한 재번역 발생 |
| **후처리 필터 & 커스텀 용어집** | 사용자 **커스텀 용어집**(`SubtitleGlossary`) 치환 + STT 환각 억제·사운드 이벤트 라벨(`[웃음]` 등)·비속어 마스킹(`SubtitleTextFilter`) | 고유명사 오역·무음 환각 텍스트 그대로 노출 |
| **성능 프리셋 & 배터리 보호** | **3단 성능 프리셋**(`UltraFast` / `Balanced` / `HighQuality`) 실시간 전환 + **화면 꺼짐 자동 일시정지** | 단일 추론 파라미터, 백그라운드 발열·배터리 소모 |
| **오버레이 UX & 갤럭시 퀵 타일** | 드래그 위치·투명도·글자 크기 조절, **더블탭 `Roll-up` 모드 & 최소화 플로팅 버블**, **갤럭시 빠른 설정창 퀵 타일**(`SubtitleTileService`) | 앱을 매번 실행해야 하는 번거로운 토글 |

---

## 시스템 아키텍처

```mermaid
flowchart LR
    A["오디오 캡처<br/>(AudioPlaybackCapture / 마이크)"] --> B["SIMD 리샘플러 & 감지기<br/>(AudioResampler / Seek / DrmSilenceMonitor)"]
    B --> C["Bounded Channel<br/>(DropOldest 백프레셔)"]
    C --> D["Silero VAD v5<br/>(DynamicVadChunker · 320ms Pre-Roll)"]
    D --> E["Whisper Turbo / SenseVoice STT<br/>(언어 힌트 전달 · 환각/비속어 필터 · 용어집)"]
    E -->|한국어 Bypass| H["2단 / Roll-up 오버레이<br/>& 대본 히스토리 (.srt/.txt)"]
    E -->|외국어 발화| F["정규화 구문 LRU 캐시<br/>(TranslationLruCache)"]
    F -->|Cache Hit ~0ms| H
    F -->|Cache Miss| G["LLamaSharp GGUF 스트리밍<br/>(BatchedExecutor + Conversation.Fork KV-Prefix)"]
    G -->|35ms UI 쓰로틀 스트리밍| H
```

### 파이프라인 핵심 설계 원칙
- **무지연 백프레셔**: 48kHz Stereo PCM을 100% Safe 하드웨어 SIMD(`Vector256`/`Vector128`/ARM64 `AdvSimd`)로 16kHz Mono Float32로 리샘플링하고, `BoundedChannel(DropOldest)`과 Seek 불연속 감지기로 탐색 시 누적 지연을 즉시 플러시합니다.
- **KV 프리픽스 1회 고정 + 토큰 스트리밍**: 불변 시스템 프롬프트를 `BatchedExecutor`에서 최초 1회만 KV 프리필한 뒤, 발화마다 `Conversation.Fork()`로 zero-copy 분기하여 `StreamingTokenDecoder`로 한글 깨짐 없이 실시간 토큰을 출력합니다.
- **메모리 안전 Hot-Swap**: 1.8B Q4 GGUF 등 대용량 모델 교체 시 모바일 LMK(Low Memory Killer)를 방지하기 위해 `EngineHotSwapCoordinator`가 `Pause → Dispose Old → Load New → Resume` 순서를 단일 직렬화합니다.

---

## 실측 성능 벤치마크

> 측정 환경: Windows x64 (`AVX2=True, SSE2=True`), `.NET 11.0.101` (`net11.0`, `Release` 빌드, 워밍업 후 중앙값) — 전체 상세 리포트는 [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md) 참조.

| 항목 | 측정 조건 | Before (v1.0.0) | After (v1.1.0) | 개선 배수 / 변화 |
| --- | --- | ---: | ---: | --- |
| **SIMD 오디오 리샘플러 + RMS** | 48kHz Stereo PCM16 60초 (2,880,000 프레임, 11.52 MB) | `6.669 ms` (`1,727.50 MB/s`) | **`3.530 ms` (`3,263.73 MB/s`)** | **1.89x** (`-47.1%`), 실시간(`0.192 MB/s`) 대비 **`~16,999x` (~17,000x)** |
| **정규화 구문 LRU 캐시 (직접 조회)** | 정규화 키 조회 100,000회 평균 vs 100 ms LLM | `100.000 ms` | **`0.000172 ms` (`0.172 µs`)** | **`~580,252x` 가속** |
| **정규화 구문 LRU 캐시 (E2E 히트)** | VAD → STT → LRU 히트 → 컨텍스트 → UI 발행 (500회 평균) | `100.000 ms` | **`0.00790 ms` (`7.90 µs`, MT 0회)** | **`~12,662x` 가속** (체감 `0 ms` 즉시 번역 출력) |
| **KV 프리픽스 고정 + 스트리밍 TTFT** | `BatchedExecutor + Conversation.Fork()` + `StreamingTokenDecoder` (6토큰 × 40ms/tok) | `373.9 ms` (전체 완료 후 출력) | **`76.9 ms` TTFT** (KV 공유 1턴 `67.3%` / 2턴 `56.4%`) | **`4.86x` 단축** (`FakeTimeProvider` 순수 디코드 기준 `240.0 ms → 40.0 ms`, **`6.00x` 단축**) |
| **`System.Text.Json` SG 매니페스트 파싱** | 기본 내장 매니페스트 1,000회 반복 | `56.999 ms` (4모델, 수제 DOM+Regex) | **`34.163 ~ 37.668 ms`** (6모델, `CoreJsonContext` SG) | 총시간 **`-33.9% ~ -40.1%`**, 모델당 **`~2.27x ~ 2.50x` 고속화** |

---

## 표준 BCL / 검증 라이브러리 리팩터링 요약

직접 작성한 보일러플레이트와 저수준 유틸리티를 .NET 11 표준 BCL 및 검증된 패키지로 대체해 안정성·성능·가독성을 모두 끌어올렸습니다.

| 영역 | 적용 기술 / 라이브러리 | 리팩터링 효과 |
| --- | --- | --- |
| **결정론적 시간 테스트** | `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`) | 수제 `ManualTimeProvider.cs`(166줄) 완전 제거, 타이머/스트리밍/무음 테스트 결정론화 |
| **매니페스트 & 상태 직렬화** | `System.Text.Json` Source Generator (`CoreJsonContext`) + `Convert.FromHexString` | `ModelManifestParser.cs` `322줄 → 147줄 (-54.3%)`, 리플렉션 없는 AOT/Trimming 친화 직렬화 |
| **벡터 수치 연산** | `System.Numerics.Tensors.TensorPrimitives` (`SumOfSquares`, `Clamp`, `Sum`) | RMS 에너지 계산·클램핑을 하드웨어 가속 표준 API로 단순화 |
| **100% Safe SIMD 오디오** | `System.Runtime.Intrinsics` (`Vector128` / `Vector256`, AVX2 / SSE2 / ARM64 `AdvSimd`) | `unsafe` 블록 없이 48kHz→16kHz 3-tap FIR 데시메이션 `3,263.73 MB/s` 달성 |
| **제로할당 버퍼** | `CommunityToolkit.HighPerformance.Buffers` | 핫패스 중간 힙 할당 최소화 및 `ArrayPool` 수명 안전성 강화 |
| **O(1) 바운디드 LRU 캐시** | .NET 11 `OrderedDictionary<TKey, TValue>` + `System.Threading.Lock` | 외부 의존성 0개로 스레드 안전한 O(1) 번역 구문 LRU 캐시 구현 |
| **공통 다운로드/임포트 파이프라인** | `ModelStagingHelper` + `AtomicFileStore` | `ModelDownloadManager` + `SafModelImporter` `397줄 → 192줄 (-51.6%)` 중복 제거 |

---

## 시나리오별 추천 조합 (원터치 설치 5종)

| 시나리오 | 추천 모델 조합 (VAD + STT + 번역) | 총 용량 | 추천 홈 프로필 / 활용 포인트 |
| --- | --- | ---: | --- |
| **🇯🇵 일본어 영상·애니·비밀모드 최상위** | `silero-vad-int8` + **`haas-ja-v1.0-int8`** (CER 4.78%) + **`hy-mt3-1.8b-q8_0`** | `~2.42 GB` | **`🔒 비밀모드·일본어`** — 삼성 브라우저 비밀모드·동영상앱에서 팝업 없이 퀵 타일 원탭 실행 + 스피커 자동 증폭 |
| **🇯🇵 일본어 초경량·장시간 저발열** | `silero-vad-int8` + **`reazonspeech-k2-v2-ja-en-int8`** (70 MB) + **`hy-mt3-1.8b-q4_k_m`** | `~1.33 GB` | **`🔒 비밀모드·일본어`** — 발열·배터리 부담 최소화, 장시간 일본어 브이로그·웹영상 시청 |
| **🇰🇷 한국어 릴스·쇼츠·다국어 범용** | `silero-vad-int8` + **`whisper-large-v3-turbo-int8`** + `hy-mt1.5-1.8b-q6_k` | `~2.34 GB` | **`🇰🇷 한국어 릴스`** 또는 **`🌐 일반 영상`** — 강한 BGM·빠른 구어체·한/영/일/중 균형 |
| **⚡ 초고속·초경량 (전 언어 저지연)** | `silero-vad-int8` + `sense-voice-small-int8` + `qwen3.5-0.8b-q4_0` | `~712 MB` | **`🎙️ 현장 통역`** — 최소 용량·최단 지연, 강의·현장 통역·보급형 기기 |
| **🇰🇷 카카오 최신 한·영 구어체 특화** | `silero-vad-int8` + `whisper-large-v3-turbo-int8` + **`kanana-2-o-1.3b-q8_0`** | `~2.41 GB` | **`🌐 일반 영상`** — 영어 유튜브·인터뷰 → 가장 자연스러운 한국어 말투 |

---

## 내장 모델 카탈로그 (2026 최신 ≤2GB 20종)

`src/GalaxyLiveSubtitle.Core/Resources/default_models_manifest.json`에 선언된 모든 모델은 주 파일 및 동반 파일(`decoder`, `joiner`, `tokens.txt`)의 **SHA-256 해시 검증** 후 원자적으로 설치됩니다.  
실시간 자막이 **중지**된 상태에서는 현재 활성(Active) 모델도 설정 화면에서 `[삭제]` 버튼으로 안전하게 언로드 후 즉시 삭제할 수 있습니다.

| 모델 ID | 카테고리 | 용량 | 추천 용도 / 요구 사양 | SHA-256 (앞 16자리) | 출처 |
| --- | :---: | ---: | --- | --- | --- |
| **`silero-vad-int8`** *(기본)* | VAD | `207.9 KB` | 초경량 INT8 양자화 16kHz 실시간 음성 활동 감지 (RAM 32 MB) | `c36d490aff5ab924...` | [GitHub `k2-fsa/sherpa-onnx`](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad.int8.onnx) |
| `silero-vad-v5` | VAD | `2.21 MB` | 표준 정밀도 16kHz 실시간 음성 활동 감지 (RAM 64 MB) | `6b99cbfd39246b67...` | [GitHub `k2-fsa/sherpa-onnx`](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad_v5.onnx) |
| **`whisper-large-v3-turbo-int8`** *(기본)* | STT | `988.6 MB`<br/>(Encoder+Decoder+Tokens) | **한국어 릴스·BGM 최강 추천** — 빠른 구어체·강한 배경음악 환경 최고 정확도 (RAM 1.5 GB) | `b02dcdf54f348741...` | [HF `csukuangfj/sherpa-onnx-whisper-turbo`](https://huggingface.co/csukuangfj/sherpa-onnx-whisper-turbo) |
| **`haas-ja-v1.0-int8`** | STT | `628.8 MB`<br/>(Encoder+Decoder+Joiner+Tokens) | **2026 일본어 전용 최강** — Third Intelligence Parakeet-TDT + Kimi Delta Attention (FLEURS 일본어 CER **4.78%**, Apache-2.0) | `3c9223f05eb8fb24...` | [HF `csukuangfj/sherpa-onnx-nemo-haas-ja-v1.0-int8`](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-haas-ja-v1.0-int8) |
| `parakeet-tdt-ctc-0.6b-ja-int8` | STT | `625.2 MB`<br/>(+ `tokens.txt`) | **NVIDIA Parakeet 0.6B JA** — ReazonSpeech 3.5만시간 학습 NeMo CTC (마침표·쉼표 `。`/`、` 내장) | `3addd00ef5bd1742...` | [HF `csukuangfj/sherpa-onnx-nemo-parakeet-tdt_ctc-0.6b-ja-35000-int8`](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt_ctc-0.6b-ja-35000-int8) |
| `reazonspeech-k2-v2-ja-en-int8` | STT | `69.9 MB`<br/>(Encoder+Decoder+Joiner+Tokens) | **70MB 초경량 일본어+외래어 전용** Zipformer — 장시간 비밀모드 시청 시 초저발열·초저지연 (Apache-2.0) | `ead1579e118b821a...` | [HF `csukuangfj/reazonspeech-k2-v2-ja-en`](https://huggingface.co/csukuangfj/reazonspeech-k2-v2-ja-en) |
| `sense-voice-small-fp32-20240717` | STT | `894.5 MB`<br/>(+ `tokens.txt`) | INT8 양자화 손실을 제거한 FP32 무손실 초고속 다국어(한/영/일/중) STT (RAM 1.5 GB) | `977016bd9c79f9eb...` | [HF `csukuangfj/sherpa-onnx-sense-voice`](https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17) |
| `whisper-small-int8` | STT | `358.1 MB`<br/>(Encoder+Decoder+Tokens) | 경량 용량으로 BGM 저항성과 한국어 정확도 균형을 맞춘 Whisper Small INT8 (RAM 768 MB) | `4cbe7b22fa9026b8...` | [HF `csukuangfj/sherpa-onnx-whisper-small`](https://huggingface.co/csukuangfj/sherpa-onnx-whisper-small) |
| `sense-voice-small-int8-20240717` | STT | `228.5 MB`<br/>(+ `tokens.txt`) | 초경량·초저지연 다국어 + 사운드 이벤트 태그(`[웃음]` 등) 인식 (RAM 512 MB) | `c71f0ce00bec95b0...` | [HF `csukuangfj/sherpa-onnx-sense-voice`](https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17) |
| **`hy-mt3-1.8b-q8_0`** | MT | `1.78 GiB` | **2026-11 최신 3세대 텐센트 102개국 번역 최강** — Hy-MT2 대비 오역 43%↓·누락 74%↓, 일→한 자막 최상위 (Apache-2.0) | `03e246991a57d31f...` | [HF `tencent/Hy-MT3-1.8B-GGUF`](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF) |
| `hy-mt3-1.8b-q4_k_m` | MT | `1.26 GiB` | **2026-11 최신 3세대 Hy-MT 3 1.8B** 고속 경량 Q4_K_M — 장시간 일본어·영어 시청 추천 (Apache-2.0) | `bae6e591103654ff...` | [HF `tencent/Hy-MT3-1.8B-GGUF`](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF) |
| `translategemma-4b-q3_k_s` | MT | `1.80 GiB` | **Google TranslateGemma 4B** (Gemma 3 기반 55개국 번역 전용 4B · 정교한 일→한 문맥·뉘앙스, 12GB+ RAM 권장) | `432364d0fb6cc981...` | [HF `mradermacher/translategemma-4b-it-GGUF`](https://huggingface.co/mradermacher/translategemma-4b-it-GGUF) |
| **`hy-mt1.5-1.8b-q6_k`** *(기본)* | MT | `1.37 GiB` | WMT24++/Flores-200 검증 번역 전용 1.8B Q6_K + 공식 Hunyuan 번역 프롬프트 (RAM 2.5 GB) | `c3819200ab9a79cb...` | [HF `tencent/HY-MT1.5-1.8B-GGUF`](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF) |
| `hy-mt1.5-1.8b-q8_0` | MT | `1.78 GiB` | ≤2GB 예산 내 무손실급 정밀도 최상위 번역 전용 모델 (갤럭시 플래그십 12GB+ RAM 추천) | `6789b06d0902f2f5...` | [HF `tencent/HY-MT1.5-1.8B-GGUF`](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF) |
| `hy-mt1.5-1.8b-q4_k_m` | MT | `1.06 GiB` | 경량 고속 번역 전용 모델 (공식 Hunyuan 번역 프롬프트, RAM 2 GB) | `4383ac0c3c8e476d...` | [HF `tencent/HY-MT1.5-1.8B-GGUF`](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF) |
| `qwen3.5-2b-q6_k` | MT | `1.47 GiB` | 2026 최신 **Qwen 3.5 2B** (Q6_K, `<think>\n\n</think>` 즉답 모드) 범용 다국어 번역 (RAM 2.5 GB) | `fc90339420b42988...` | [HF `unsloth/Qwen3.5-2B-GGUF`](https://huggingface.co/unsloth/Qwen3.5-2B-GGUF) |
| `qwen3.5-0.8b-q4_0` | MT | `483.7 MB` | 2026 최신 **Qwen 3.5 0.8B** (ARM64 Q4_0 커널 최적화 + 즉답 모드) 초저지연 번역 (RAM 1 GB) | `444406ddd926550c...` | [HF `unsloth/Qwen3.5-0.8B-GGUF`](https://huggingface.co/unsloth/Qwen3.5-0.8B-GGUF) |
| `exaone-4.0-1.2b-q8_0` | MT | `1.27 GiB` | **LG EXAONE 4.0 1.2B** (Q8_0, 공식 EXAONE 템플릿) 영어 → 자연스러운 한국어 구어체 번역 특화 (RAM 2 GB) | `cc0b2a3f447e134c...` | [HF `LGAI-EXAONE/EXAONE-4.0-1.2B-GGUF`](https://huggingface.co/LGAI-EXAONE/EXAONE-4.0-1.2B-GGUF) |
| **`kanana-2-o-1.3b-q8_0`** | MT | `1.45 GiB` | **카카오 2026-12 공개 Kanana-2-o 1.3B** 텍스트 디코더 (Q8_0, BF16 대비 98.2% 일치 · 한/영 구어체·한국어 지식 최상위, `step35` 네이티브) | `37deebc0a6be19d3...` | [HF `Xylolabs/kanana-2-o-1.3b-GGUF`](https://huggingface.co/Xylolabs/kanana-2-o-1.3b-GGUF) |
| `kanana-2-o-1.3b-q5_k_m` | MT | `1.01 GiB` | **카카오 Kanana-2-o 1.3B** 경량 고속 빌드 (OBS+GPTQ Q5_K_M · 4-bit 손실 회피 권장 티어, RAM 2 GB) | `b76826fd7e0e0b35...` | [HF `Xylolabs/kanana-2-o-1.3b-GGUF`](https://huggingface.co/Xylolabs/kanana-2-o-1.3b-GGUF) |

> **Powered by Kanana · 라이선스 및 오디오 인코더 현황:**  
> - `Kanana-2-o-1.3b` 가중치는 APK에 포함되지 않으며, 사용자가 모델 매니저를 통해 Hugging Face에서 온디맨드로 내려받습니다. 해당 모델은 **Kanana Open License Agreement** (*Copyright © KAKAO Corp. All Rights Reserved*)를 따릅니다.  
> - `Kanana-2-o-1.3b`의 텍스트 디코더(`step35` + `kanana2` 프리토크나이저)는 `LLamaSharp 0.30.0`(`libllama.so`)에서 100% 네이티브 구동됩니다. 반면 122M 오디오 인코더(`kanana-2-audio-encoder-tiny`)는 현재 PyTorch(`safetensors`) 전용으로 공개되어 `sherpa-onnx`/`llama.cpp libmtmd.so` 네이티브 지원이 추가되는 즉시 앱 재빌드 없이 `ModelCategory.Omni` 플러그인 카탈로그로 Hot-Swap 연동할 수 있습니다.

---

## 설치 및 사용 가이드 (Samsung Galaxy)

### 1. APK 설치
1. [GitHub Releases (`v1.5.1`)](https://github.com/tjdskaqks/GalaxyLiveSubtitle/releases/tag/v1.5.1)에서 `GalaxyLiveSubtitle-v1.5.1-android-arm64.apk`를 내려받아 설치합니다 (Android 10 / API 29 이상 ARM64 기기).
2. 필요 시 `SHA256SUMS.txt`로 APK 무결성을 확인합니다.

### 2. 필수 권한 허용
- **다른 앱 위에 표시 (`SYSTEM_ALERT_WINDOW`)**: 동영상 플레이어 위에 실시간 자막 오버레이 표시
- **화면/내부 오디오 캡처 (`MediaProjection`)** 또는 **마이크 (`RECORD_AUDIO`)**: 내부 미디어 재생음 또는 현장 음성(통역/강의) 캡처
- **알림 (`POST_NOTIFICATIONS`)**: 백그라운드 포그라운드 서비스 제어 및 상태 표시

### 3. 모델 준비 & 삼성 브라우저 비밀모드 상시 사용 가이드
- **삼성 브라우저 비밀모드(시크릿모드) 상시 사용자 원탭 세팅**:
  1. 앱 **`모델` 탭**에서 **`🇯🇵 일본어 영상·애니·비밀모드 최상위`** (또는 장시간 저발열 **`🇯🇵 일본어 초경량`**) 조합을 원터치 설치합니다.
  2. **`홈` 탭** 상단 시청 프로필에서 **`🔒 비밀모드·일본어`** 칩을 한 번만 선택합니다 (`마이크 수음 + 스피커 자동 증폭 + 일본어 고정 + 한국어 상단 자막` 자동 저장).
  3. 이후 삼성 브라우저 비밀모드(웹플레이어 또는 삼성 동영상 앱 전체화면 전환 포함)에서 일본 영상을 볼 때 **상단 퀵 타일만 탭하면 화면 녹화 팝업 없이 0초 지연으로 즉시 자막이 시작**됩니다.
- **온라인 다운로드**: 일반 다국어/릴스 용도는 `모델` 탭에서 **`한국어 릴스·쇼츠·다국어 범용 최적`**(`silero-vad-int8`, `whisper-large-v3-turbo-int8`, `hy-mt1.5-1.8b-q6_k`)을 원터치로 다운로드하면 SHA-256 검증 후 자동 활성화됩니다.
- **한국어 릴스/쇼츠 권장 설정**: 언어 힌트를 `한국어(ko)`로 고정하고 STT 모델을 `Whisper Large-v3 Turbo (INT8)`로 활성화하면 번역 단계를 생략하고 강한 BGM 환경에서도 높은 한국어 자막 정확도를 얻을 수 있습니다.
- **Samsung Knox 보안 폴더 / 오프라인 SAF 내보내기 & 일괄 임포트**:
  - 일반 프로필 앱의 **`모델` 탭 → `Knox 보안 폴더 · 로컬 모델 이동` 카드**에서 **`[보안 폴더용 내보내기]`**로 이미 받은 모델을 공유 폴더(예: `Download`)에 복사 → 삼성 `내 파일` 앱에서 해당 폴더를 보안 폴더로 이동 → 보안 폴더 앱에서 **`[폴더 일괄 임포트]`**로 폴더를 선택하면 SHA-256 검증 후 모든 모델을 중복 다운로드 없이 한 번에 가져오고 자동 활성화합니다 (`MANAGE_EXTERNAL_STORAGE` 권한 불필요).

### 4. 퀵 타일 실행 & 오버레이 제어
- 갤럭시 상단 **빠른 설정창(Quick Settings)** 편집에서 **실시간 자막(GalaxyLiveSubtitle)** 타일을 추가하면 어느 앱에서든 원탭으로 자막을 켜고 끌 수 있습니다.
- 오버레이를 **드래그**해 위치를 옮기고, **더블탭**으로 `Roll-up` 표시 모드를 전환하거나 **최소화 플로팅 버블**로 접어둘 수 있습니다.
- 세션 종료 후 설정 화면에서 누적된 대본을 **`.srt`** 또는 **`.txt`** 파일로 즉시 내보낼 수 있습니다.

---

## 로컬 개발 & `.NET 11` 빌드 가이드

Windows(비관리자 사용자 로컬 SDK 설치 포함) 기준 빌드 절차입니다.

```powershell
# 1. 저장소 클론
git clone https://github.com/tjdskaqks/GalaxyLiveSubtitle.git
cd GalaxyLiveSubtitle

# 2. .NET 11 / JDK 21 / Android SDK 환경 변수 주입 (PowerShell 5.1+)
. .\scripts\use-env.ps1

# 3. 전체 xUnit 단위·통합·벤치마크 테스트 실행 (279개 테스트)
dotnet test tests/GalaxyLiveSubtitle.Tests/GalaxyLiveSubtitle.Tests.csproj --nologo

# 4. Release 솔루션 빌드 + 서명된 Android ARM64 APK / AAB 패키징
# (CoreCLR ReadyToRun 복원을 위해 --no-restore 플래그는 생략)
dotnet build GalaxyLiveSubtitle.sln -c Release --nologo
```

빌드가 완료되면 `src/GalaxyLiveSubtitle.Android/bin/Release/net11.0-android/`에 다음 산출물이 생성됩니다.
- `com.galaxylivesubtitle.app-Signed.apk` (`lib/arm64-v8a/` 내 Sherpa-ONNX 2종 + LLamaSharp 5종 = 네이티브 AI `.so` 7종 및 .NET 11 CoreCLR 포함)
- `com.galaxylivesubtitle.app-Signed.aab`

---

## 프로젝트 구조 & 문서

```text
GalaxyLiveSubtitle/
├── GalaxyLiveSubtitle.sln
├── global.json                                  # .NET 11.0.100 SDK 고정
├── scripts/use-env.ps1                          # 로컬 .NET 11 / JDK 21 / Android SDK 경로 주입
├── docs/
│   ├── ADR-001-on-device-subtitle-architecture.md  # 온디바이스 아키텍처·Knox SAF·Hot-Swap ADR
│   └── BENCHMARKS.md                            # Before/After 실측 성능 벤치마크 상세 리포트
├── src/
│   ├── GalaxyLiveSubtitle.Core/                 # net11.0 순수 핵심 라이브러리 (UI/Android 비의존)
│   │   ├── Abstractions/                        # VAD / STT / MT / Time / UI Sink 인터페이스
│   │   ├── Audio/                               # SIMD AudioResampler, MicrophoneAutoGain, Seek, DrmSilenceMonitor, Bounded Channel
│   │   ├── Engines/                             # Sherpa-ONNX VAD/Whisper/SenseVoice/Transducer/NeMoCtc, LLamaSharp BatchedExecutor KV-Fork 번역기
│   │   ├── Inference/                           # SubtitleOrchestrator, DynamicVadChunker(Pre-Roll), LRU Cache, Glossary, Filter, Preset
│   │   ├── Models/ & Resources/                 # 모델 도메인 타입 & default_models_manifest.json (20종, ≤2GB)
│   │   ├── Serialization/                       # System.Text.Json Source Generator (CoreJsonContext)
│   │   ├── Services/                            # ModelManager, DownloadManager, SafModelImporter, HotSwapCoordinator
│   │   ├── Transcript/                          # SubtitleHistoryStore & .srt/.txt Exporter
│   │   └── Ui/                                  # OverlayStyleSettings, ViewingProfileCatalog, ModelPresetCatalog, ModelCatalogPresenter, QuickTileStateController
│   └── GalaxyLiveSubtitle.Android/              # net11.0-android (ARM64) Galaxy 호스트 앱
│       ├── Activities/                          # SettingsActivity, MediaProjectionTrampolineActivity
│       ├── Overlay/                             # OverlayWindowManager (2단/Roll-up/버블/드래그/Fade-out)
│       ├── Platform/                            # AndroidSafStreamSource, OverlayPreferencesStore, AndroidUiFactory
│       ├── Runtime/                             # SubtitleRuntimeHost (화면 꺼짐 자동 일시정지 & 라이프사이클)
│       └── Services/                            # AudioCaptureForegroundService, SubtitleTileService (퀵 타일)
└── tests/
    └── GalaxyLiveSubtitle.Tests/                # 279개 xUnit 테스트 (단위 · 통합 · 성능 벤치마크)
```

### 참고 문서
- [ADR-001: 온디바이스 실시간 번역 자막 아키텍처 및 로컬 SDK 환경](docs/ADR-001-on-device-subtitle-architecture.md)
- [v1.1.0 성능 및 코드베이스 벤치마크 리포트](docs/BENCHMARKS.md)
