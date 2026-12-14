# GalaxyLiveSubtitle

> **Samsung Galaxy 플래그십을 위한 100% 온디바이스 실시간 동영상·음성 번역 자막 오버레이 앱**  
> 외부 서버 전송 없이 기기 내부에서 즉시 음성을 인식(STT)하고 자연스러운 한국어 자막으로 스트리밍 번역(MT)합니다.

![.NET 11 / C# 14](https://img.shields.io/badge/.NET_11_%2F_C%23_14-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Android ARM64](https://img.shields.io/badge/Android_ARM64-Galaxy_Flagship-3DDC84?style=flat-square&logo=android&logoColor=white)
![100% On-Device](https://img.shields.io/badge/Inference-100%25_On--Device-0A7E8C?style=flat-square)
![242 xUnit Tests Passing](https://img.shields.io/badge/xUnit_Tests-242%2F242_Passing-2EA043?style=flat-square)
![GitHub Release v1.1.0](https://img.shields.io/badge/Release-v1.1.0-1F6FEB?style=flat-square&logo=github)

---

## 핵심 특징 & 경쟁 앱 대비 강점

| 영역 | GalaxyLiveSubtitle v1.1.0 | 일반 클라우드/번역 자막 앱 |
| --- | --- | --- |
| **프라이버시 & 오프라인 추론** | **100% 온디바이스 제로 클라우드 추론** — 오디오·자막 파이프라인에 네트워크(`HttpClient`) 의존성 0개, 비행기 모드에서도 완전 동작 | 오디오·텍스트 외부 서버 전송 필수, 오프라인 동작 불가 또는 과금 제한 |
| **플러그인 모델 매니저 & Hot-Swap** | 앱 재배포 없이 VAD/STT/MT 모델 다운로드, **Samsung Knox 보안 폴더 SAF 로컬 임포트**, 메모리 안전 **무중단 Hot-Swap**(`Pause → Dispose → Load → Resume`) | 단일 고정 모델 또는 앱 재설치·재시작 필요 |
| **실시간 대본 히스토리 & 내보내기** | 세션 발화 타임라인 자동 누적(`SubtitleHistoryStore`) 및 원터치 **`.srt` / `.txt` 내보내기**(`SubtitleTranscriptExporter`) | 휘발성 자막만 표시, 자막 파일 추출 미지원 |
| **듀얼 오디오 소스 & DRM 보호 감지** | 내부 미디어(`AudioPlaybackCapture`) + **마이크 실시간 통역/강의** 모드 전환, DRM 차단 무음 지속 시 자동 안내(`DrmSilenceMonitor`) | 단일 소스 제한, DRM 무음 시 원인 파악 불가 |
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
    C --> D["Silero VAD v5<br/>(DynamicVadChunker)"]
    D --> E["SenseVoice STT<br/>(언어 분기 / 환각·비속어 필터 / 용어집)"]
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

## 내장 모델 카탈로그 (6종)

`src/GalaxyLiveSubtitle.Core/Resources/default_models_manifest.json`에 선언된 모든 모델은 주 파일 및 동반 파일(`tokens.txt`)의 **SHA-256 해시 검증** 후 원자적으로 설치됩니다.

| 모델 ID | 카테고리 | 용량 | 추천 용도 / 요구 사양 | SHA-256 (앞 16자리) | 출처 |
| --- | :---: | ---: | --- | --- | --- |
| **`silero-vad-int8`** *(기본)* | VAD | `207.9 KB` (`212,860 B`) | 초경량 INT8 양자화 16kHz 실시간 음성 활동 감지 (최소 RAM 32 MB) | `c36d490aff5ab924...` | [GitHub `k2-fsa/sherpa-onnx`](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad.int8.onnx) |
| `silero-vad-v5` | VAD | `2.21 MB` (`2,313,101 B`) | 표준 정밀도 16kHz 실시간 음성 활동 감지 (최소 RAM 64 MB) | `6b99cbfd39246b67...` | [GitHub `k2-fsa/sherpa-onnx`](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad_v5.onnx) |
| **`sense-voice-small-int8-20240717`** *(기본)* | STT | `228.15 MB` (`239,233,841 B`)<br/>+ `tokens.txt` (`308.5 KB`) | 한/영/일/중/광둥어 자동 언어 감지 및 저지연 온디바이스 STT (최소 RAM 512 MB) | `c71f0ce00bec95b0...`<br/>(`tokens.txt`: `f449eb28dc567533...`) | [Hugging Face `csukuangfj/sherpa-onnx-sense-voice`](https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17) |
| `qwen2.5-0.5b-instruct-q4_0` | MT | `408.87 MB` (`428,730,208 B`) | 초저지연 실시간 자막용 초경량 다국어 → 한국어 번역 (GPU 24 레이어 권장, 최소 RAM 768 MB) | `7671c0c304e6ce5a...` | [Hugging Face `Qwen/Qwen2.5-0.5B-Instruct-GGUF`](https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF) |
| **`hy-mt1.5-1.8b-q4_k_m`** *(기본)* | MT | `1.06 GB` (`1,133,080,512 B`) | 실시간 동영상 자막 번역 최적화 기본 GGUF 모델 (GPU 28 레이어 권장, 최소 RAM 2,048 MB) | `4383ac0c3c8e476d...` | [Hugging Face `tencent/HY-MT1.5-1.8B-GGUF`](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF) |
| `qwen2.5-1.5b-instruct-q4_k_m` | MT | `1.04 GB` (`1,117,320,736 B`) | 범용 경량 다국어 인스트럭트 백업 번역 모델 (GPU 28 레이어 권장, 최소 RAM 2,048 MB) | `6a1a2eb6d15622bf...` | [Hugging Face `Qwen/Qwen2.5-1.5B-Instruct-GGUF`](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF) |

---

## 설치 및 사용 가이드 (Samsung Galaxy)

### 1. APK 설치
1. [GitHub Releases (`v1.1.0`)](https://github.com/tjdskaqks/GalaxyLiveSubtitle/releases/tag/v1.1.0)에서 `GalaxyLiveSubtitle-v1.1.0-android-arm64.apk`를 내려받아 설치합니다 (Android 10 / API 29 이상 ARM64 기기).
2. 필요 시 `SHA256SUMS.txt`로 APK 무결성을 확인합니다.

### 2. 필수 권한 허용
- **다른 앱 위에 표시 (`SYSTEM_ALERT_WINDOW`)**: 동영상 플레이어 위에 실시간 자막 오버레이 표시
- **화면/내부 오디오 캡처 (`MediaProjection`)** 또는 **마이크 (`RECORD_AUDIO`)**: 내부 미디어 재생음 또는 현장 음성(통역/강의) 캡처
- **알림 (`POST_NOTIFICATIONS`)**: 백그라운드 포그라운드 서비스 제어 및 상태 표시

### 3. 모델 준비 (직접 다운로드 또는 Samsung Knox 보안 폴더 SAF 임포트)
- **온라인 다운로드**: 앱 내 `모델 매니저`에서 기본 3종(`silero-vad-int8`, `sense-voice-small-int8-20240717`, `hy-mt1.5-1.8b-q4_k_m`)을 원터치로 다운로드하면 SHA-256 검증 후 자동 활성화됩니다.
- **Samsung Knox 보안 폴더 / 오프라인 SAF 로컬 임포트**:
  - 네트워크가 차단된 환경이나 Knox 보안 폴더 내부에서는 PC 등에서 미리 내려받은 `.onnx`, `tokens.txt`, `.gguf` 파일을 Android 파일 선택기(SAF, `ACTION_OPEN_DOCUMENT`)로 선택해 앱 전용 내부 저장소로 바로 임포트할 수 있습니다 (`MANAGE_EXTERNAL_STORAGE` 권한 불필요).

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

# 3. 전체 xUnit 단위·통합·벤치마크 테스트 실행 (242개 테스트)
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
│   │   ├── Audio/                               # SIMD AudioResampler, Seek, DrmSilenceMonitor, Bounded Channel
│   │   ├── Engines/                             # Sherpa-ONNX VAD/STT, LLamaSharp BatchedExecutor KV-Fork 번역기
│   │   ├── Inference/                           # SubtitleOrchestrator, DynamicVadChunker, LRU Cache, Glossary, Filter, Preset
│   │   ├── Models/ & Resources/                 # 모델 도메인 타입 & default_models_manifest.json (6종)
│   │   ├── Serialization/                       # System.Text.Json Source Generator (CoreJsonContext)
│   │   ├── Services/                            # ModelManager, DownloadManager, SafModelImporter, HotSwapCoordinator
│   │   ├── Transcript/                          # SubtitleHistoryStore & .srt/.txt Exporter
│   │   └── Ui/                                  # OverlayStyleSettings, ModelCatalogPresenter, QuickTileStateController
│   └── GalaxyLiveSubtitle.Android/              # net11.0-android (ARM64) Galaxy 호스트 앱
│       ├── Activities/                          # SettingsActivity, MediaProjectionTrampolineActivity
│       ├── Overlay/                             # OverlayWindowManager (2단/Roll-up/버블/드래그/Fade-out)
│       ├── Platform/                            # AndroidSafStreamSource, OverlayPreferencesStore, AndroidUiFactory
│       ├── Runtime/                             # SubtitleRuntimeHost (화면 꺼짐 자동 일시정지 & 라이프사이클)
│       └── Services/                            # AudioCaptureForegroundService, SubtitleTileService (퀵 타일)
└── tests/
    └── GalaxyLiveSubtitle.Tests/                # 242개 xUnit 테스트 (단위 · 통합 · 성능 벤치마크)
```

### 참고 문서
- [ADR-001: 온디바이스 실시간 번역 자막 아키텍처 및 로컬 SDK 환경](docs/ADR-001-on-device-subtitle-architecture.md)
- [v1.1.0 성능 및 코드베이스 벤치마크 리포트](docs/BENCHMARKS.md)
