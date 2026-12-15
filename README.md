<p align="center">
  <img src="docs/assets/hero-banner.png" alt="GalaxyLiveSubtitle Hero Banner" width="100%" />
</p>

<p align="center">
  <img src="docs/assets/app-icon.png" alt="GalaxyLiveSubtitle App Icon" width="84" />
</p>

# GalaxyLiveSubtitle

**유튜브·릴스·일본어 영상 위에 실시간 한국어 자막을 띄웁니다. 서버 전송 없이, 갤럭시 기기 안에서 바로.**

외국어 영상에 자막이 없거나, 클라우드 번역 앱의 월 구독료·지연·음성 외부 전송이 부담스러울 때 사용하세요.  
비행기 모드에서도 동작하며, 갤럭시 빠른 설정창(퀵 타일) 한 번으로 어떤 영상 앱 위에도 자막을 켤 수 있습니다.

[![Latest Release](https://img.shields.io/github/v/release/tjdskaqks/GalaxyLiveSubtitle?style=flat-square&color=1F6FEB&logo=github)](https://github.com/tjdskaqks/GalaxyLiveSubtitle/releases/latest)
![100% On-Device](https://img.shields.io/badge/Inference-100%25_On--Device-0A7E8C?style=flat-square)
![.NET 11 / Android ARM64](https://img.shields.io/badge/.NET_11-Galaxy_ARM64-3DDC84?style=flat-square&logo=android&logoColor=white)
![297 xUnit Tests Passing](https://img.shields.io/badge/xUnit_Tests-297%2F297_Passing-2EA043?style=flat-square)

<p>
  <a href="https://github.com/tjdskaqks/GalaxyLiveSubtitle/releases/latest"><strong>⬇️ 최신 APK 다운로드 (Galaxy ARM64)</strong></a>
  &nbsp;·&nbsp;
  <a href="#3단계-빠른-시작">🚀 3분 설치 가이드</a>
  &nbsp;·&nbsp;
  <a href="#상황별-추천-사용법">🎯 상황별 추천 세팅</a>
  &nbsp;·&nbsp;
  <a href="#samsung-knox-보안-폴더-이동">🔒 Knox 보안 폴더</a>
  &nbsp;·&nbsp;
  <a href="#개발자--엔지니어링-상세">🛠️ 아키텍처 & 빌드</a>
</p>

> **English TL;DR:** 100% on-device real-time AI subtitle & Korean translation overlay for Samsung Galaxy (Android ARM64, `.NET 11`, `Sherpa-ONNX`, `LLamaSharp`). Zero cloud inference calls (enforced by unit tests), works in Airplane Mode, supports 20 hot-swappable local models (≤2 GB), Portrait/Landscape independent drag positioning, and Quick Settings Tile launch.

---

## 왜 GalaxyLiveSubtitle인가요?

| 핵심 가치 | GalaxyLiveSubtitle | 일반 클라우드 번역 자막 앱 |
| --- | --- | --- |
| **음성·화면 외부 전송 0%** | 추론 코드에 네트워크 의존성 0개(자동 테스트 검증). 비행기 모드·사내 강의·비밀모드에서도 데이터 유출·구독료 없이 평생 무료 사용 | 음성을 외부 서버로 전송해야 동작, 무료 시간 제한·월 구독 과금 |
| **끊김 없는 실시간 속도** | 이전 문장을 번역하는 동안 다음 문장의 음성 인식을 병렬 처리하고, 자주 쓰는 일·영·중 표현 120여 종은 0ms로 즉시 출력 | 문장마다 순차 대기해 빠른 대화·애니·릴스에서 자막이 뒤처짐 |
| **영상 가림 없는 자막 화면** | 한국어 번역을 위쪽에 크게 보여주고, 세로·가로모드 드래그 위치를 따로 기억하며 릴스 좋아요·댓글 버튼을 피함 | 화면 회전 시 자막 위치가 어긋나거나 숏폼 버튼과 겹침 |
| **앱 재설치 없는 최신 AI 교체** | 일본어 전용(`Haas-ja`, `Hy-MT 3`), 릴스/BGM 특화(`Whisper Turbo`), 카카오 한·영 특화(`Kanana-2`) 등 20종을 원터치 교체 | 고정된 구형 모델만 제공하거나 모델 교체 불가 |

---

## 상황별 추천 사용법

앱을 설치한 뒤 **모델 탭**에서 아래 조합 중 하나를 원터치로 받고, **홈 탭**의 시청 프로필을 고르면 바로 시작할 수 있습니다.

| 시청 상황 | 추천 AI 팩 (원터치 설치) | 용량 | 추천 홈 프로필 / 포인트 |
| --- | --- | ---: | --- |
| **🌐 유튜브·일반 다국어 (처음 추천)** | **기본 추천** (`Whisper Turbo` + `HY-MT 1.5`) | `~2.34 GB` | **`🌐 일반 영상`** — 한·영·일·중 자동 감지, 보안 영상 감지 시 3초 내 마이크 자동 전환 |
| **⚡ 용량 최소·가장 빠른 체험** | **빠른 시작** (`SenseVoice` + `Qwen 3.5 0.8B`) | `~712 MB` | **`🎙️ 현장 통역`** — 1분 내 설치, 발열·배터리 부담 최소, 강의·현장 실시간 통역 |
| **🇯🇵 일본어 애니·웹영상·비밀모드** | **일본어 최상** (`Haas-ja v1.0` + `Hy-MT 3`) | `~2.42 GB` | **`🔒 비밀모드·일본어`** — 녹화 팝업 없이 퀵 타일 즉시 실행 + 작은 스피커 자동 증폭 |
| **🇯🇵 장시간 일본어 저발열 시청** | **일본어 저발열** (`ReazonSpeech` + `Hy-MT 3`) | `~1.33 GB` | **`🔒 비밀모드·일본어`** — 용량 절반으로 장시간 브이로그·웹영상 발열 최소화 |
| **🇰🇷 한국어 릴스·쇼츠 / 영어→한국어** | **기본 추천** 또는 **카카오 `Kanana-2-o`** | `~2.34~2.41 GB` | **`🇰🇷 한국어 릴스`**(번역 0ms, 우측 버튼 회피) / 영어 유튜브 자연스러운 구어체 |

---

## 3단계 빠른 시작

### 1단계 · 최신 APK 설치
1. [**최신 GitHub Release 페이지**](https://github.com/tjdskaqks/GalaxyLiveSubtitle/releases/latest)에서 `GalaxyLiveSubtitle-*-android-arm64-Signed.apk`를 내려받아 설치합니다 (Android 10 / API 29 이상 갤럭시 ARM64).
2. 필요 시 함께 제공되는 `SHA256SUMS.txt`로 파일 무결성을 검증할 수 있습니다.

### 2단계 · 필수 권한 2개 허용 (전송·저장 없음)
- **영상 위에 자막 띄우기 (`SYSTEM_ALERT_WINDOW`)**: 자막 창을 영상 위에 표시하는 데만 쓰이며 화면 내용을 저장·전송하지 않습니다.
- **소리 듣기 (`MediaProjection` 또는 `RECORD_AUDIO`)**: 재생 중인 영상 소리 또는 마이크 음성을 기기 안에서 실시간으로만 처리하며 녹음 파일을 남기지 않습니다.

### 3단계 · 원터치 AI 팩 설치 & 퀵 타일 실행
1. 하단 **모델** 탭에서 원하는 추천 팩을 한 번만 다운로드합니다(Wi-Fi 권장 · 완료 후 오프라인 평생 사용).
2. 갤럭시 상단 **빠른 설정창(Quick Settings)** 편집에서 **실시간 자막** 타일을 추가하면 어느 앱에서든 한 번의 탭으로 자막을 켜고 끌 수 있습니다.
3. 자막·미니 버블을 **드래그**해 세로/가로 위치를 각각 저장하고, **더블탭**으로 4줄 Roll-up 모드를 전환하며, 시청 후 **고급** 탭에서 **`.srt` / `.txt`** 대본으로 내보낼 수 있습니다.

> **삼성 브라우저 비밀모드(시크릿모드) 팁:** **홈** 탭에서 **`🔒 비밀모드·일본어`** 프로필을 한 번만 켜두면 이후 삼성 브라우저 비밀모드나 삼성 동영상 앱 전체화면에서도 녹화 확인 팝업 없이 상단 퀵 타일로 즉시 자막을 켤 수 있습니다.

---

## Samsung Knox 보안 폴더 이동

보안 폴더에 앱을 복제 설치했을 때 대용량 AI 모델을 다시 내려받을 필요가 없습니다.

1. 일반 프로필 앱의 **모델 탭 → Knox 보안 폴더 · 로컬 모델 이동** 카드에서 **`[보안 폴더용 내보내기]`**로 이미 설치된 모델을 공유 폴더(예: `Download`)에 복사합니다.
2. 삼성 **내 파일** 앱에서 해당 폴더를 보안 폴더로 이동합니다.
3. 보안 폴더 안의 앱에서 **`[폴더 일괄 임포트]`**를 선택하면 `SHA-256` 무결성 검증 후 모든 모델이 중복 다운로드 없이 한 번에 복원·활성화됩니다(`MANAGE_EXTERNAL_STORAGE` 권한 불필요).

---

## 개발자 & 엔지니어링 상세

### 시스템 아키텍처 (STT ↔ MT 2단계 병렬 파이프라인)

```mermaid
flowchart LR
    A["오디오 캡처<br/>(AudioPlaybackCapture / 마이크 + AGC)"] --> B["SIMD 리샘플러 & 감지기<br/>(48kHz→16kHz / Seek / DrmSilenceMonitor)"]
    B --> C["Stage 1: Zero-Alloc Silero VAD v5<br/>+ Zero-Copy STT (Haas-ja / Whisper / SenseVoice)"]
    C -->|비동기 Bounded Queue · 병렬 오버랩| D["Stage 2: 번역 & 자막 워커"]
    D -->|한국어 Bypass / 0ms 일상 구문 사전 / LRU 캐시| E["2단 · Roll-up · 버블 오버레이<br/>(세로/가로 독립 좌표 · .srt/.txt)"]
    D -->|Cache Miss| F["LLamaSharp 0.30 GGUF 스트리밍<br/>(FlashAttention · KV-Prefix 사전 워밍업 · 동적 토큰 예산)"]
    F -->|35ms 쓰로틀 스트리밍| E
```

### 설계·디자인·마케팅 문서 (SSOT)
- [**DESIGN.md**](DESIGN.md) — OLED True Black 3-Tier 시맨틱 토큰, Emil Kowalski `110~200ms ease-out` 모션 물리, Lucide 24×24 아이콘 규격
- [**.agents/product-marketing.md**](.agents/product-marketing.md) — 제품 포지셔닝, JTBD 4 Forces, 고객 어휘 및 브랜드 가치 트레이드오프
- [**ADR-001: 온디바이스 실시간 번역 자막 아키텍처**](docs/ADR-001-on-device-subtitle-architecture.md)
- [**실측 성능 벤치마크 리포트**](docs/BENCHMARKS.md)

### 실측 성능 요약

> 측정 환경: Windows x64 (`AVX2=True`), `.NET 11.0` (`net11.0`, `Release`), 워밍업 후 중앙값 — 전체 상세는 [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md) 참조.

| 항목 | 측정 조건 | 결과 | 개선 효과 |
| --- | --- | ---: | --- |
| **SIMD 오디오 리샘플러 + RMS** | 48kHz Stereo PCM16 60초 (`11.52 MB`) | **`3.530 ms` (`3,263.73 MB/s`)** | 실시간(`0.192 MB/s`) 대비 **`~17,000x`** |
| **0ms 일상 표현 사전 / LRU 캐시** | 120+ 일·영·중 구문 / E2E 정규화 히트 | **`0.0079 ms` (`7.90 µs`, LLM 0회)** | 100 ms LLM 대비 **`~12,662x` 가속** |
| **KV 프리픽스 고정 + 사전 워밍업** | `BatchedExecutor` + `Conversation.Fork()` + `FlashAttention` | **TTFT `76.9 ms`** (첫 발화 프리필 0ms) | 일괄 출력 대비 **`4.86x ~ 6.00x` 단축** |
| **`.NET 11` 표준 BCL 활용** | `CoreJsonContext` SG, `TensorPrimitives`, `OrderedDictionary`, `Lock`, `FakeTimeProvider` | **매니페스트 파싱 `2.27x ~ 2.50x`** | 리플렉션·보일러플레이트 대폭 제거 |

<details>
<summary><strong>📦 내장 AI 모델 카탈로그 전체 보기 (2026 최신 ≤2 GB 20종 · SHA-256 무결성 검증)</strong></summary>

<br/>

`src/GalaxyLiveSubtitle.Core/Resources/default_models_manifest.json`에 선언된 모든 모델은 주 파일 및 동반 파일(`decoder`, `joiner`, `tokens.txt`)의 **SHA-256 해시 검증** 후 원자적으로 설치됩니다. 실시간 자막 중지 상태에서는 활성(Active) 모델도 즉시 언로드 후 삭제할 수 있습니다.

| 모델 ID | 카테고리 | 용량 | 추천 용도 / 요구 사양 | SHA-256 (앞 16자리) | 출처 |
| --- | :---: | ---: | --- | --- | --- |
| **`silero-vad-int8`** *(기본)* | VAD | `207.9 KB` | 초경량 INT8 16kHz 실시간 음성 활동 감지 (RAM 32 MB) | `c36d490aff5ab924...` | [GitHub `k2-fsa/sherpa-onnx`](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad.int8.onnx) |
| `silero-vad-v5` | VAD | `2.21 MB` | 표준 정밀도 16kHz 실시간 음성 활동 감지 (RAM 64 MB) | `6b99cbfd39246b67...` | [GitHub `k2-fsa/sherpa-onnx`](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad_v5.onnx) |
| **`whisper-large-v3-turbo-int8`** *(기본)* | STT | `988.6 MB` | 한국어 릴스·강한 BGM·다국어 균형 최강 (RAM 1.5 GB) | `b02dcdf54f348741...` | [HF `csukuangfj/sherpa-onnx-whisper-turbo`](https://huggingface.co/csukuangfj/sherpa-onnx-whisper-turbo) |
| **`haas-ja-v1.0-int8`** | STT | `628.8 MB` | 2026 일본어 전용 최강 (Parakeet-TDT + Kimi Delta Attention, FLEURS CER 4.78%) | `3c9223f05eb8fb24...` | [HF `csukuangfj/sherpa-onnx-nemo-haas-ja-v1.0-int8`](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-haas-ja-v1.0-int8) |
| `parakeet-tdt-ctc-0.6b-ja-int8` | STT | `625.2 MB` | NVIDIA Parakeet 0.6B JA (구두점 `。`/`、` 내장) | `3addd00ef5bd1742...` | [HF `csukuangfj/sherpa-onnx-nemo-parakeet-tdt_ctc-0.6b-ja-35000-int8`](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt_ctc-0.6b-ja-35000-int8) |
| `reazonspeech-k2-v2-ja-en-int8` | STT | `69.9 MB` | 70 MB 초경량 일본어+외래어 전용 Zipformer (저발열) | `ead1579e118b821a...` | [HF `csukuangfj/reazonspeech-k2-v2-ja-en`](https://huggingface.co/csukuangfj/reazonspeech-k2-v2-ja-en) |
| `sense-voice-small-fp32-20240717` | STT | `894.5 MB` | FP32 무손실 초고속 다국어(한/영/일/중) STT | `977016bd9c79f9eb...` | [HF `csukuangfj/sherpa-onnx-sense-voice`](https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17) |
| `whisper-small-int8` | STT | `358.1 MB` | 경량 BGM 저항성·한국어 균형 Whisper Small INT8 | `4cbe7b22fa9026b8...` | [HF `csukuangfj/sherpa-onnx-whisper-small`](https://huggingface.co/csukuangfj/sherpa-onnx-whisper-small) |
| `sense-voice-small-int8-20240717` | STT | `228.5 MB` | 초경량 다국어 + 사운드 이벤트 태그(`[웃음]` 등) | `c71f0ce00bec95b0...` | [HF `csukuangfj/sherpa-onnx-sense-voice`](https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17) |
| **`hy-mt3-1.8b-q8_0`** | MT | `1.78 GiB` | 2026-11 최신 3세대 텐센트 102개국 번역 최강 (Apache-2.0) | `03e246991a57d31f...` | [HF `tencent/Hy-MT3-1.8B-GGUF`](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF) |
| `hy-mt3-1.8b-q4_k_m` | MT | `1.26 GiB` | 3세대 Hy-MT 3 1.8B 고속 경량 Q4_K_M | `bae6e591103654ff...` | [HF `tencent/Hy-MT3-1.8B-GGUF`](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF) |
| `translategemma-4b-q3_k_s` | MT | `1.80 GiB` | Google TranslateGemma 4B (55개국 번역 전용, 12GB+ RAM 권장) | `432364d0fb6cc981...` | [HF `mradermacher/translategemma-4b-it-GGUF`](https://huggingface.co/mradermacher/translategemma-4b-it-GGUF) |
| **`hy-mt1.5-1.8b-q6_k`** *(기본)* | MT | `1.37 GiB` | WMT24++/Flores-200 검증 번역 전용 1.8B Q6_K | `c3819200ab9a79cb...` | [HF `tencent/HY-MT1.5-1.8B-GGUF`](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF) |
| `hy-mt1.5-1.8b-q8_0` | MT | `1.78 GiB` | ≤2 GB 예산 내 무손실급 정밀도 번역 전용 모델 | `6789b06d0902f2f5...` | [HF `tencent/HY-MT1.5-1.8B-GGUF`](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF) |
| `hy-mt1.5-1.8b-q4_k_m` | MT | `1.06 GiB` | 경량 고속 번역 전용 모델 | `4383ac0c3c8e476d...` | [HF `tencent/HY-MT1.5-1.8B-GGUF`](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF) |
| `qwen3.5-2b-q6_k` | MT | `1.47 GiB` | 2026 최신 Qwen 3.5 2B (`<think>\n\n</think>` 즉답 모드) | `fc90339420b42988...` | [HF `unsloth/Qwen3.5-2B-GGUF`](https://huggingface.co/unsloth/Qwen3.5-2B-GGUF) |
| `qwen3.5-0.8b-q4_0` | MT | `483.7 MB` | ARM64 Q4_0 커널 최적화 초저지연 번역 모델 | `444406ddd926550c...` | [HF `unsloth/Qwen3.5-0.8B-GGUF`](https://huggingface.co/unsloth/Qwen3.5-0.8B-GGUF) |
| `exaone-4.0-1.2b-q8_0` | MT | `1.27 GiB` | LG EXAONE 4.0 1.2B 영어 → 자연스러운 한국어 구어체 | `cc0b2a3f447e134c...` | [HF `LGAI-EXAONE/EXAONE-4.0-1.2B-GGUF`](https://huggingface.co/LGAI-EXAONE/EXAONE-4.0-1.2B-GGUF) |
| **`kanana-2-o-1.3b-q8_0`** | MT | `1.45 GiB` | 카카오 2026-12 공개 Kanana-2-o 1.3B (Q8_0, 한/영 구어체 최상위) | `37deebc0a6be19d3...` | [HF `Xylolabs/kanana-2-o-1.3b-GGUF`](https://huggingface.co/Xylolabs/kanana-2-o-1.3b-GGUF) |
| `kanana-2-o-1.3b-q5_k_m` | MT | `1.01 GiB` | 카카오 Kanana-2-o 1.3B 경량 고속 빌드 (Q5_K_M) | `b76826fd7e0e0b35...` | [HF `Xylolabs/kanana-2-o-1.3b-GGUF`](https://huggingface.co/Xylolabs/kanana-2-o-1.3b-GGUF) |

> **Powered by Kanana:** `Kanana-2-o-1.3b` 가중치는 APK에 포함되지 않으며 Hugging Face에서 온디맨드로 내려받습니다 (**Kanana Open License Agreement**, *Copyright © KAKAO Corp. All Rights Reserved*). 텍스트 디코더는 `LLamaSharp 0.30.0`에서 네이티브 구동됩니다.

</details>

### 로컬 개발 & `.NET 11` 빌드 가이드

```powershell
# 1. 저장소 클론
git clone https://github.com/tjdskaqks/GalaxyLiveSubtitle.git
cd GalaxyLiveSubtitle

# 2. .NET 11 / JDK 21 / Android SDK 환경 변수 주입 (PowerShell 5.1+)
. .\scripts\use-env.ps1

# 3. 전체 xUnit 단위·통합·안전성 테스트 실행 (297개 테스트)
dotnet test tests/GalaxyLiveSubtitle.Tests/GalaxyLiveSubtitle.Tests.csproj --nologo

# 4. Release 솔루션 빌드 + 서명된 Android ARM64 AAB / APK 패키징
# (CoreCLR ReadyToRun 복원을 위해 --no-restore 플래그는 생략)
dotnet build GalaxyLiveSubtitle.sln -c Release --nologo
dotnet publish src/GalaxyLiveSubtitle.Android/GalaxyLiveSubtitle.Android.csproj -c Release -p:AndroidPackageFormat=apk --nologo
```

### 프로젝트 구조

```text
GalaxyLiveSubtitle/
├── DESIGN.md                                    # OLED Dark 디자인 시스템 & 모션 토큰 명세
├── .agents/product-marketing.md                 # 제품 마케팅·포지셔닝·카피 SSOT
├── GalaxyLiveSubtitle.sln
├── global.json                                  # .NET 11.0 SDK 고정
├── scripts/use-env.ps1                          # 로컬 .NET 11 / JDK 21 / Android SDK 경로 주입
├── docs/                                        # ADR-001, BENCHMARKS.md, 배너/아이콘 에셋
├── src/
│   ├── GalaxyLiveSubtitle.Core/                 # net11.0 순수 핵심 라이브러리 (UI/Android 비의존)
│   └── GalaxyLiveSubtitle.Android/              # net11.0-android (ARM64) Galaxy 호스트 앱 + Lucide 벡터 아이콘
└── tests/
    └── GalaxyLiveSubtitle.Tests/                # 297개 xUnit 테스트 (단위 · 통합 · JNI 안전성 · 벤치마크)
```
