# Product Marketing Context — GalaxyLiveSubtitle

- **Document version**: `1.0.0`
- **Last updated**: `2026-12-15`
- **Product**: GalaxyLiveSubtitle (Open-Source `.NET 11` Android App for Samsung Galaxy)

---

## 1. Product Overview

- **One-line description**: 삼성 갤럭시 기기 안에서 외부 서버 전송 없이 유튜브·릴스·일본어 영상 위에 실시간 한국어 번역 자막을 띄우는 100% 온디바이스 오버레이 앱.
- **What it does**: 기기 내부 오디오 또는 스피커 음성을 실시간으로 인식해 원문과 한국어 번역 자막을 어떤 영상 플레이어 위에도 띄워 줍니다. 앱을 다시 빌드하지 않고 설정에서 20종의 로컬 AI 모델을 원터치로 교체(Hot-Swap)할 수 있으며, 비행기 모드에서도 동작합니다.
- **Product category**: Android On-Device Real-Time Subtitle & Translation Overlay (Privacy-First AI Utility).
- **Business model**: 100% Free & Open-Source (MIT), ₩0 cloud API cost, 0 subscriptions, 0 telemetry.

## 2. Target Audience & Jobs-To-Be-Done (JTBD)

- **Primary Audience**: Samsung Galaxy flagship (Snapdragon ARM64) users who watch Japanese, English, or Chinese videos (YouTube, anime, web players, Samsung Internet Secret Mode, Instagram Reels, TikTok) or attend live foreign-language lectures.
- **Core Jobs-To-Be-Done**:
  1. **무자막 외국어 영상 즉시 이해**: 자막이 없는 일본어·영어·중국어 영상을 보면서 앱 전환 없이 화면 위에서 바로 한국어 자막을 읽는다.
  2. **완전 비공개 오프라인 시청**: 민감한 영상·사내 강의·비밀모드 시청 시 음성이나 화면 데이터가 외부 클라우드 서버로 절대 전송되지 않게 한다.
  3. **숏폼·가로 영상 방해 없는 시청**: 릴스/쇼츠의 좋아요·댓글 버튼이나 가로 전체화면 영상을 가리지 않는 위치에 자막을 두고 퀵 타일로 한 번에 켜고 끈다.

## 3. Problems & Pain Points

- YouTube 자동 번역 자막이 없거나, 외부 웹플레이어·삼성 동영상 앱·비밀모드 영상에는 자막 기능 자체가 없다.
- 기존 실시간 번역 자막 앱은 유료 월 구독, 무료 시간 제한, 네트워크 지연, 그리고 사용자의 음성·시청 내용을 외부 서버로 전송하는 프라이버시 부담이 있다.
- 기존 온디바이스 앱들은 단일 모델 고정, 강한 BGM/빠른 말투에서 첫 음절 잘림, 화면 회전 시 자막 이탈, 보안 영상에서 무음 멈춤 문제가 발생한다.

## 4. Competitive Landscape

- **Direct competitors (Cloud live-caption / screen-translator apps)**: 월 구독 과금, 음성 외부 서버 전송, 오프라인 사용 불가, 비밀번호/보안 영상 차단 시 대응 불가.
- **Secondary competitors (Android Live Caption / Samsung Live Translate)**: 지원 언어·실시간 이중 자막 커스터마이징·용어집·`.srt` 대본 저장·커스텀 AI 모델 교체(Haas-ja, Hy-MT 3, Kanana-2 등) 불가.
- **Indirect competitors (수동 자막 다운로드 / 브라우저 확장)**: 모바일 앱·릴스·삼성 동영상 앱에서 동작하지 않고 영상마다 파일을 찾는 마찰이 크다.

## 5. Key Differentiation

1. **추론 시 클라우드 통신 0% (코드 레벨 검증)**: `Core.Inference` / `Core.Engines` 어셈블리에 `HttpClient` 의존성이 0개임을 단위 테스트(`NativeEngineAdaptersTests`)가 매 빌드마다 강제 검증합니다.
2. **20종 플러그인 모델 원터치 Hot-Swap**: 2026 최신 일본어 특화(`Haas-ja v1.0`, `Hy-MT 3 1.8B`), 릴스/BGM 특화(`Whisper Large-v3 Turbo`), 카카오 한국어 특화(`Kanana-2-o-1.3b`) 모델을 재설치 없이 즉시 교체합니다.
3. **STT↔MT 2단계 병렬 파이프라인 + 0ms 일상 표현 사전**: 이전 문장을 번역하는 동안 다음 문장의 음성 인식을 병렬 완료하고, 고빈도 일·영·중 표현 120여 종은 LLM 호출 없이 0ms로 즉시 출력합니다.
4. **갤럭시 특화 통합**: 빠른 설정창 퀵 타일 원탭 실행, 삼성 인터넷 비밀모드/보호 영상 2.8초 자동 마이크 전환(+자동 증폭), Knox 보안 폴더 SAF 일괄 모델 이동, 세로/가로모드 독립 드래그 좌표.

## 6. Objections & Anti-Personas

- **Objection 1: "권한(다른 앱 위에 표시/오디오)이 불안해요"** → 화면이나 녹음을 저장·전송하지 않으며, 추론 파이프라인에 네트워크 코드 자체가 없고 오픈소스로 공개되어 있습니다.
- **Objection 2: "AI 모델 용량이 크고 설치가 복잡할 것 같아요"** → 712MB 초경량 빠른 시작 팩부터 상황별 원터치 팩을 제공하며, 최초 1회 다운로드 후 평생 오프라인으로 사용합니다.
- **Objection 3: "보안 폴더나 비밀모드에서도 되나요?"** → 비밀모드 원탭 프로필(녹화 팝업 0회)과 보안 폴더 SAF 일괄 임포트(중복 다운로드 0회)를 기본 내장합니다.
- **Anti-Persona**: 구형 저사양(4GB RAM 미만) 안드로이드 기기 사용자, 클라우드 기반 고정밀 후반 작업용 자막 편집기를 찾는 사용자.

## 7. Switching Dynamics (JTBD Four Forces)

- **Push**: 월 구독료, 서버 전송 불안, 자막 없는 일본어/해외 웹영상, 릴스 BGM 오인식.
- **Pull**: 무료·오프라인·비행기 모드 동작, 퀵 타일 1탭 시작, 최신 AI 모델 자유 교체.
- **Habit**: "그냥 자막 있는 영상만 보자" 또는 브라우저 자동번역만 쓰던 습관.
- **Anxiety**: APK 직접 설치, 초기 모델 다운로드 시간, 갤럭시 발열 우려 → `SHA-256` 무결성 검증·712MB 저발열 팩·즉시 삭제 기능으로 해소.

## 8. Customer Language (Verbatim Vocabulary)

- **Use**: "서버 전송 0%", "비행기 모드에서도 동작", "영상 위에 바로 띄우기", "녹화 팝업 없이", "좋아요 버튼 안 가림", "가로모드 위치 따로 기억", "최초 1회만 받으면 평생 오프라인".
- **Avoid in primary UI/Hero**: `VAD`, `STT`, `MT`, `CER 4.78%`, `Q6_K`, `DRM`, `SHA-256` (기술 상세/개발자 섹션·`모델 정보`로 분리).

## 9. Brand Values (with "What It Costs Us")

1. **음성과 화면은 절대 기기를 떠나지 않는다**
   - *What it costs us*: 클라우드 대형 API를 쓰면 초기 용량 0MB로 더 쉽게 높은 번역 품질을 낼 수 있지만, 이를 포기하고 700MB~2.4GB 온디바이스 모델 최적화와 메모리 관리를 직접 감수한다.
   - *Enforced in*: `NativeEngineAdaptersTests.InferenceAndEngineTypes_HaveZeroHttpClientDependencies`.
2. **한계를 숨기지 않고 솔직하게 말한다**
   - *What it costs us*: "모든 언어·모든 기기 완벽 지원" 같은 과장 카피를 쓰지 못한다.
   - *Enforced in*: `ModelPresetCatalog`의 모든 프리셋에 `LimitationHint`(용량·언어 범위·BGM 한계) 필수 노출.
3. **영상을 방해하지 않는 조용한 정밀함**
   - *What it costs us*: 화려한 팝업 투어나 장식적 애니메이션을 배제하고 `300ms` 미만 `ease-out`과 OLED 순흑 캔버스만 사용한다.
   - *Enforced in*: `DESIGN.md`, `AndroidUiFactory`, `OverlayWindowManager`.

## 10. Verified Proof Points

- **100% On-Device Verified**: 추론/엔진 계층 `HttpClient` 참조 0건 자동 테스트.
- **SIMD Audio Resampler**: 48kHz Stereo → 16kHz Mono `3,263.73 MB/s` (실시간 대비 ~17,000x).
- **Instant Phrase Fast-Path**: 120+ 일·영·중 고빈도 구어 0ms 즉시 출력 + LRU 정규화 캐시 `7.90 µs`.
- **20 Verified Models**: 2026 최신 일본어·한국어·다국어 ≤2GB 모델 카탈로그(전 URL 무결성 검증).

## Changelog
- `1.0.0` (`2026-12-15`): Initial SSOT drafted from codebase and `coreyhaines31/marketingskills` audit.
