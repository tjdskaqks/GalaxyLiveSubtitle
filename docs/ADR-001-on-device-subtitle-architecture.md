# ADR-001: 갤럭시 100% 온디바이스 실시간 번역 자막 오버레이 아키텍처 및 로컬 SDK 환경

- **상태**: 채택됨 (Accepted)
- **날짜**: 2026-12-13
- **대상 플랫폼**: Samsung Galaxy Flagship (ARM64, Android 10 / API 29 이상, 컴파일 API 37 / 타깃 API 34~37)
- **기술 스택**: .NET 11 / C# 14 (`net11.0`, `net11.0-android`), `org.k2fsa.sherpa.onnx` (2.0.4), `LLamaSharp` + `LLamaSharp.Backend.Cpu.Android` (0.30.0)

---

## 1. 컨텍스트 및 핵심 목표

갤럭시 플래그십 기기에서 재생 중인 동영상(로컬 플레이어, 브라우저, 보안 폴더 내 플레이어 등)의 내부 오디오를 실시간으로 캡처하여 **외부 서버 전송 없이 100% 온디바이스**로 음성 인식(STT) 및 한국어 자막 번역(MT)을 수행하고, 시스템 오버레이로 즉시 표시하는 경량 단독 앱을 구축한다.

---

## 2. 로컬 SDK 환경 구성 내역 (비관리자 Windows 무인 구성)

Windows 비관리자(`IsAdmin: False`) 환경에서는 `C:\Program Files\dotnet` 및 시스템 경로에 쓰기 권한이 없으므로, 모든 빌드 도구를 사용자 로컬 영역(`%LOCALAPPDATA%`)에 격리 설치한다.

| 구성 요소 | 설치 경로 | 버전 / 패키지 |
|---|---|---|
| Java JDK | `%LOCALAPPDATA%\Programs\jdk-21` | Microsoft OpenJDK 21 (`21.0.13.1 LTS`) |
| Android SDK | `%LOCALAPPDATA%\Android\Sdk` | `cmdline-tools;latest`, `platform-tools` (37.0.3), `platforms;android-34`, `platforms;android-35`, `platforms;android-36`, `platforms;android-37.0`, `build-tools;35.0.0` (및 필요 시 `37.0.0`) |
| .NET SDK | `%LOCALAPPDATA%\Microsoft\dotnet` | .NET `11.0.101` + `android` 워크로드 (`37.2.65/11.0.100`) |

> 참고: .NET 11 Android 워크로드(`Microsoft.Android.Sdk.Windows 37.2.65`)의 기본 `net11.0-android` 타깃은 컴파일 시 API 37(`platforms;android-37.0`)을 요구하므로 `android-34`, `android-35`, `android-36`과 함께 `platforms;android-37.0`을 설치한다.

### 세션 독립성 및 MSBuild Fallback 전략
- Windows에서 사용자 환경변수(`JAVA_HOME`, `ANDROID_HOME`, `ANDROID_SDK_ROOT`, `Path`)를 설정해도 이미 실행 중인 셸이나 IDE 프로세스에는 즉시 반영되지 않는다.
- 이를 보완하기 위해:
  1. `scripts/use-env.ps1` 스크립트를 제공하여 새 PowerShell 세션에서 `. .\scripts\use-env.ps1`로 즉시 경로를 주입한다.
  2. `src/GalaxyLiveSubtitle.Android/GalaxyLiveSubtitle.Android.csproj`에 `<JavaSdkDirectory>`와 `<AndroidSdkDirectory>` MSBuild fallback 조건 속성을 명시하여, 환경변수가 누락된 빌드 에이전트나 Rider에서도 일관된 APK 빌드가 보장되도록 한다.

---

## 3. 100% 온디바이스 제로 클라우드 추론 격리 원칙

- **오디오·자막 데이터의 외부 유출 원천 차단**:
  - 캡처된 PCM 오디오 버퍼, VAD 상태, STT 인식 텍스트, MT 번역 문맥 및 최종 자막은 어떠한 경우에도 네트워크 소켓으로 전송하지 않는다.
  - 추론 파이프라인(`GalaxyLiveSubtitle.Core`의 Audio/VAD/STT/MT 계층)에는 `HttpClient` 의존성을 주입하지 않으며, 네트워크 권한(`INTERNET`)은 사용자가 명시적으로 트리거하는 **모델 매니저 다운로드**(`ModelManagerService`)에만 제한적으로 사용한다.
- **오프라인 완전 동작**:
  - 모델 파일이 기기 내부 저장소에 준비되거나 로컬 임포트되면 비행기 모드에서도 실시간 자막 생성이 100% 동일하게 동작한다.

---

## 4. 플러그인형 `models_manifest.json` 스키마 및 동반 파일 무결성 검증

모델 교체와 확장을 앱 재배포 없이 지원하기 위해 선언적 매니페스트(`schemaVersion: "1.0"`)를 사용한다.
기본 매니페스트는 `GalaxyLiveSubtitle.Core`에 EmbeddedResource(`default_models_manifest.json`)로 포함되며, Android APK의 `Assets/models_manifest.json`으로 동기 링크된다.

### 기본 내장 모델 4종
1. **`silero-vad-v5`** (`category: "vad"`, `engineType: "SherpaOnnx"`, `recommendedGpuLayerCount: 0`)
2. **`sense-voice-small-int8-20240717`** (`category: "stt"`, `engineType: "SherpaOnnx"`, `companionFiles: ["tokens.txt"]`, `recommendedGpuLayerCount: 0`)
3. **`hy-mt1.5-1.8b-q4_k_m`** (`category: "mt"`, `engineType: "LlamaCpp"`, `recommendedGpuLayerCount: 28`, 한국어 자막 전용 `promptTemplate`)
4. **`qwen2.5-1.5b-instruct-q4_k_m`** (`category: "mt"`, `engineType: "LlamaCpp"`, `recommendedGpuLayerCount: 28`, 백업 번역 모델)

### 무결성 및 원자적 설치 원칙
- 모든 주 모델 파일 및 `companionFiles`(예: SenseVoice의 `tokens.txt`)는 64자리 소문자 hex `sha256` 해시를 가진다.
- 다운로드는 `.tmp` 임시 파일로 스트리밍 기록하면서 동시에 SHA-256을 계산하고, 주 파일과 모든 동반 파일의 해시가 일치할 때만 최종 모델 디렉터리로 원자적 이동(atomic rename)한다.
- 디스크 여유 공간을 사전 검사하고, 동일 카테고리의 구버전/손상 잔여 `.tmp` 파일을 자동 정리하여 플래그십 기기 스토리지 낭비를 방지한다.

---

## 5. Knox 보안 폴더 SAF 로컬 임포트 전략

Samsung Knox 보안 폴더 등 격리된 프로필이나 오프라인 환경에서는 직접 인터넷 다운로드가 제한되거나 사용자가 PC에서 내려받은 `.onnx`/`.gguf` 가중치를 재사용하고 싶을 수 있다.
- Android Storage Access Framework(SAF, `ACTION_OPEN_DOCUMENT`)를 통해 사용자가 선택한 로컬 파일 스트림(`ContentResolver.OpenInputStream`)을 앱 전용 내부 저장소(`FilesDir/models/...`)로 복사한다.
- 임포트 시에도 파일 확장자, 크기, 선택적 매니페스트 SHA-256 검증을 거쳐 검증된 모델 레지스트리에 등록한다.
- 별도의 광범위한 외부 저장소 권한(`MANAGE_EXTERNAL_STORAGE`) 없이 Android 10+ Scoped Storage 및 Knox 격리 정책을 완벽히 준수한다.

---

## 6. 엔진 Hot-Swap 메모리 안전 순서

모바일 환경에서 1.8B Q4 GGUF 모델(약 1.2~2.0GB RAM 점유)과 STT 모델이 동시에 두 벌 적재되면 즉각 LMK(Low Memory Killer)에 의해 앱이 종료될 수 있다. 따라서 런타임 모델 교체(Hot-Swap)는 반드시 다음의 단일 직렬화 순서를 `SemaphoreSlim` / 상태 머신으로 강제한다.

```text
1. Pause Pipeline      : 오디오 소비 중단 및 진행 중 추론 작업 완료 대기 (Drain)
2. Dispose Old Engine  : 기존 네이티브 핸들(SherpaOnnx / LLamaWeights / LLamaContext) 명시적 Dispose + GC 수거 유도
3. Load New Engine     : 신규 모델 가중치 및 동반 파일 검증 후 로드 (실패 시 안전 폴백 또는 일시정지 상태 유지)
4. Resume Pipeline     : 채널 잔여 오래된 프레임 플러시 후 오디오 소비 재개
```

---

## 7. 2단계 온디바이스 추론 파이프라인 설계

### 오디오 전처리 및 백프레셔
- `AudioPlaybackCapture`로 수집한 48kHz Stereo PCM을 안티앨리어싱 저역통과 필터링 후 16kHz Mono Float32로 다운샘플링한다.
- `System.Threading.Channels` Bounded Channel(`DropOldest`)을 사용하여 추론 지연이 발생하더라도 UI/오디오 스레드가 블로킹되거나 지연이 누적(drift)되지 않도록 한다.
- 에너지/타임스탬프 기반 Seek 불연속 감지기가 탐색(Seek) 이벤트를 포착하면 즉시 대기 큐와 진행 중 번역 컨텍스트를 플러시(Seek Flush)한다.

### 1단계: VAD + STT (`SherpaOnnx`)
- **Silero VAD v5 동적 청킹**: 발화 종료 침묵 `0.35s`에서 빠르게 문장을 끊어 체감 지연을 최소화하되, 긴 독백 시 무한 대기를 방지하기 위해 최대 발화 길이 `4.5s`에서 강제 청킹한다.
- **SenseVoice 언어 태그 분기**: SenseVoice 출력의 언어 태그(`<|ko|>`, `<|en|>`, `<|ja|>`, `<|zh|>`, `<|yue|>`)를 파싱한다.
  - 이미 한국어(`<|ko|>`)인 경우 2단계 LLM 번역을 생략(Bypass)하고 즉시 자막으로 출력하여 지연과 배터리를 절감한다.
  - 외국어 발화인 경우 원문을 먼저 선표시(또는 번역 대기 표시)한 뒤 2단계 번역 엔진으로 전달한다.

### 2단계: 문맥 인식 자막 번역 (`LLamaSharp` Vulkan / CPU)
- `promptTemplate`의 `{source_lang}`, `{context_block}`, `{source_text}` 슬롯을 채워 한국어 자막 전용 프롬프트를 생성한다.
- **1~2문장 슬라이딩 윈도우**: 직전 1~2개 번역 쌍만 `{context_block}`에 유지하여 대명사·호칭 일관성을 확보하면서도 KV 캐시와 프롬프트 프리필(prefill) 시간을 최소화한다.
- **GPU 오프로드 및 안전 폴백**: 플래그십 Adreno/Xclipse GPU 환경에서는 `recommendedGpuLayerCount`(기본 28) 기반 Vulkan 오프로드를 시도하고, 드라이버 비호환이나 메모리 부족 시 자동으로 CPU 백엔드(`gpuLayerCount = 0`)로 폴백한다.
- **자막 수명 관리**: 번역 완료 시 즉시 오버레이를 갱신하며, 새로운 발화가 없을 경우 `3.5s` 후 부드럽게 Fade-out 처리한다.
