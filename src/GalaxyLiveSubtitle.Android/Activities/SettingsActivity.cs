using System.Text;
using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Provider;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Widget;
using GalaxyLiveSubtitle.Android.Platform;
using GalaxyLiveSubtitle.Android.Runtime;
using GalaxyLiveSubtitle.Android.Services;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Transcript;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Activities;

/// <summary>
/// One UI dark-friendly main control panel and plugin model manager for Galaxy Live Subtitle.
/// Handles permissions, dual audio source, language/display/performance presets, glossary,
/// live transcript history with SAF .SRT/.TXT export, and unified model download/SAF import.
/// </summary>
[Activity(
    Name = "com.galaxylivesubtitle.app.SettingsActivity",
    Label = "@string/app_name",
    MainLauncher = true,
    Exported = true,
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar")]
public sealed class SettingsActivity : Activity
{
    private const int RequestCodeRuntimePermissions = 7001;
    private const int RequestCodeSafDocument = 7002;
    private const int RequestCodeExportSrt = 7003;
    private const int RequestCodeExportTxt = 7004;
    private const int MaxDisplayedHistoryRows = 25;

    private static readonly string[] AudioSourceLabels =
    [
        "내부 동영상 오디오 (AudioPlaybackCapture)",
        "마이크 통역 (DRM·해외 강의·대면)"
    ];

    private static readonly string[] LanguageHintLabels =
    [
        "자동 감지 (Auto)",
        "영어 고정 (English)",
        "일본어 고정 (Japanese)",
        "중국어 고정 (Chinese)",
        "한국어 고정 (Korean)"
    ];

    private static readonly string[] DisplayModeLabels =
    [
        "이중 언어 (원문 + 한국어 번역)",
        "한국어 번역만 표시 (가림 최소화)",
        "원문만 표시 (번역 OFF · 초절전 쉐도잉)"
    ];

    private static readonly string[] PresetLabels =
    [
        "초고속 (UltraFast · 260ms / 컨텍스트 0)",
        "균형 (Balanced · 350ms / 컨텍스트 1)",
        "고품질 (HighQuality · 550ms / 컨텍스트 2)"
    ];

    private SubtitleRuntimeHost _host = null!;
    private readonly Dictionary<string, DownloadProgress> _activeDownloads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (ProgressBar Bar, TextView Label)> _downloadProgressViews = new(StringComparer.OrdinalIgnoreCase);

    private ModelsManifest? _manifest;
    private IReadOnlyList<InstalledModelRecord> _installedModels = [];
    private PendingSafImportSession? _pendingSafImport;
    private bool _suppressUiEvents;

    private TextView _runtimeStatusBadge = null!;
    private LinearLayout _drmWarningBanner = null!;
    private TextView _permissionStatusText = null!;
    private Button _overlayPermissionButton = null!;
    private Button _runtimePermissionsButton = null!;
    private Button _toggleServiceButton = null!;

    private Spinner _audioSourceSpinner = null!;
    private Spinner _languageHintSpinner = null!;
    private Spinner _displayModeSpinner = null!;
    private Spinner _presetSpinner = null!;

    private Switch _dragModeSwitch = null!;
    private Switch _rollUpSwitch = null!;
    private Switch _bubbleSwitch = null!;
    private Switch _soundEventSwitch = null!;
    private Switch _profanitySwitch = null!;

    private TextView _fontSizeLabel = null!;
    private SeekBar _fontSizeSeekBar = null!;
    private TextView _alphaLabel = null!;
    private SeekBar _alphaSeekBar = null!;

    private EditText _glossaryEditText = null!;
    private TextView _historyCountBadge = null!;
    private LinearLayout _historyListContainer = null!;

    private TextView _storageStatusText = null!;
    private Button _refreshCatalogButton = null!;
    private LinearLayout _modelsContainer = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _host = SubtitleRuntimeHost.GetOrCreate(this);

        BuildUi();
        BindInitialControls();

        _host.RuntimeStateChanged += OnRuntimeStateChanged;
        _host.StyleSettingsChanged += OnHostStyleSettingsChanged;
        _host.RuntimePreferencesChanged += OnHostRuntimePreferencesChanged;
        _host.HistoryStore.Changed += OnTranscriptHistoryChanged;
        _host.DrmSilenceMonitor.DrmSuspectedChanged += OnDrmSuspectedChanged;

        _ = InitializeModelCatalogAsync();
    }

    protected override void OnResume()
    {
        base.OnResume();
        RefreshPermissionAndRuntimeViews();
        RefreshDrmBanner(_host.DrmSilenceMonitor.IsDrmSuspected);
        RenderTranscriptHistory();
        RefreshFreeStorageLabel();
    }

    protected override void OnDestroy()
    {
        _host.RuntimeStateChanged -= OnRuntimeStateChanged;
        _host.StyleSettingsChanged -= OnHostStyleSettingsChanged;
        _host.RuntimePreferencesChanged -= OnHostRuntimePreferencesChanged;
        _host.HistoryStore.Changed -= OnTranscriptHistoryChanged;
        _host.DrmSilenceMonitor.DrmSuspectedChanged -= OnDrmSuspectedChanged;
        base.OnDestroy();
    }

#pragma warning disable CA1422
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
#pragma warning restore CA1422

        switch (requestCode)
        {
            case RequestCodeSafDocument:
                HandleSafPickerResult(resultCode, data);
                break;
            case RequestCodeExportSrt:
                HandleTranscriptExportResult(resultCode, data, isSrt: true);
                break;
            case RequestCodeExportTxt:
                HandleTranscriptExportResult(resultCode, data, isSrt: false);
                break;
        }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == RequestCodeRuntimePermissions)
        {
            RefreshPermissionAndRuntimeViews();
        }
    }

    private void BuildUi()
    {
        var scrollView = new ScrollView(this);
        scrollView.SetBackgroundColor(Color.Rgb(14, 18, 24));

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var outerPad = AndroidUiFactory.DpToPx(this, 16);
        root.SetPadding(outerPad, AndroidUiFactory.DpToPx(this, 24), outerPad, AndroidUiFactory.DpToPx(this, 36));

        // Branded One UI AI Hero Header
        _runtimeStatusBadge = AndroidUiFactory.CreatePillBadge(this, "대기 중", Color.Rgb(51, 65, 85), Color.Rgb(226, 232, 240));
        root.AddView(BuildBrandedHeroHeader());

        // DRM Silence Alert Banner (shown only when DRM digital silence is suspected)
        _drmWarningBanner = BuildDrmWarningBanner();
        root.AddView(_drmWarningBanner);

        // Card 1: Runtime & Permissions
        root.AddView(BuildRuntimeControlCard());

        // Card 2: Audio Source, Language, Display Mode & Performance Preset
        root.AddView(BuildInferenceOptionsCard());

        // Card 3: Overlay Style, Roll-up & Bubble Controls
        root.AddView(BuildOverlayStyleCard());

        // Card 4: Custom Glossary
        root.AddView(BuildGlossaryCard());

        // Card 5: Live Transcript History & .SRT / .TXT Export
        root.AddView(BuildTranscriptHistoryCard());

        // Card 6: Plugin Model Manager
        root.AddView(BuildModelManagerCard());

        scrollView.AddView(root);
        SetContentView(scrollView);
    }

    private FrameLayout BuildBrandedHeroHeader()
    {
        var radiusPx = AndroidUiFactory.DpToPx(this, 18);
        var heroCard = new FrameLayout(this)
        {
            Background = AndroidUiFactory.CreateRoundedBackground(Color.Rgb(14, 18, 24), radiusPx),
            ClipToOutline = true
        };
        heroCard.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            AndroidUiFactory.DpToPx(this, 148));

        var bannerImage = new ImageView(this);
        bannerImage.SetImageResource(Resource.Drawable.app_hero_banner);
        bannerImage.SetScaleType(ImageView.ScaleType.CenterCrop);
        heroCard.AddView(bannerImage, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent));

        // Vertical scrim for crisp white typography over the hero artwork
        var scrim = new View(this)
        {
            Background = new GradientDrawable(
                GradientDrawable.Orientation.TopBottom,
                [
                    Color.Argb(68, 14, 18, 24).ToArgb(),
                    Color.Argb(232, 14, 18, 24).ToArgb()
                ])
        };
        heroCard.AddView(scrim, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent));

        // Subtle rounded border overlay
        var borderOverlay = new View(this)
        {
            Background = AndroidUiFactory.CreateRoundedBackground(
                Color.Transparent,
                radiusPx,
                Color.Rgb(51, 65, 85),
                AndroidUiFactory.DpToPx(this, 1))
        };
        heroCard.AddView(borderOverlay, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent));

        var contentRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        contentRow.SetGravity(GravityFlags.CenterVertical);
        var pad = AndroidUiFactory.DpToPx(this, 14);
        contentRow.SetPadding(pad, pad, pad, pad);

        var logoSize = AndroidUiFactory.DpToPx(this, 48);
        var logoView = new ImageView(this)
        {
            Background = AndroidUiFactory.CreateRoundedBackground(
                Color.Rgb(11, 18, 32),
                AndroidUiFactory.DpToPx(this, 12)),
            ClipToOutline = true
        };
        logoView.SetImageResource(Resource.Drawable.app_logo_mark);
        logoView.SetScaleType(ImageView.ScaleType.CenterCrop);
        contentRow.AddView(logoView, new LinearLayout.LayoutParams(logoSize, logoSize)
        {
            RightMargin = AndroidUiFactory.DpToPx(this, 12)
        });

        var titleCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        titleCol.AddView(AndroidUiFactory.CreateTextView(this, "Galaxy Live Subtitle", 20f, Color.White, bold: true));
        titleCol.AddView(AndroidUiFactory.CreateTextView(this, "100% 온디바이스 실시간 번역 자막 · v1.3.0", 12f, Color.Rgb(203, 213, 225)));
        contentRow.AddView(titleCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = AndroidUiFactory.DpToPx(this, 8)
        });
        contentRow.AddView(_runtimeStatusBadge);

        heroCard.AddView(contentRow, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Bottom));

        return heroCard;
    }

    private LinearLayout BuildDrmWarningBanner()
    {
        var banner = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            Visibility = ViewStates.Gone,
            Background = AndroidUiFactory.CreateRoundedBackground(
                Color.Rgb(120, 53, 15),
                AndroidUiFactory.DpToPx(this, 14),
                Color.Rgb(251, 191, 36),
                AndroidUiFactory.DpToPx(this, 1))
        };
        var pad = AndroidUiFactory.DpToPx(this, 12);
        banner.SetPadding(pad, pad, pad, pad);
        banner.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 12)
        };

        banner.AddView(AndroidUiFactory.CreateTextView(
            this,
            "DRM 보호 콘텐츠 무음이 감지되었습니다 (8초 이상 디지털 무음). 넷플릭스 등 DRM 앱은 '마이크 통역' 모드로 전환하면 바로 자막을 볼 수 있습니다.",
            12.5f,
            Color.Rgb(254, 243, 199)));

        var switchMicBtn = AndroidUiFactory.CreateActionButton(this, "마이크 통역 모드로 전환", Color.Rgb(217, 119, 6));
        switchMicBtn.Click += (_, _) =>
        {
            _host.UpdateRuntimePreferences(p => p with { AudioSource = AudioSourceMode.Microphone });
            Toast.MakeText(this, "마이크 통역 모드로 전환했습니다. 자막을 다시 시작해 주세요.", ToastLength.Short)?.Show();
        };
        banner.AddView(switchMicBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 8)
        });
        return banner;
    }

    private LinearLayout BuildRuntimeControlCard()
    {
        var card = AndroidUiFactory.CreateSectionCard(this);
        card.AddView(AndroidUiFactory.CreateSectionHeader(this, "실시간 자막 제어 및 권한"));

        _permissionStatusText = AndroidUiFactory.CreateTextView(this, "권한 상태를 확인하는 중...", 13f, Color.Rgb(203, 213, 225));
        _permissionStatusText.SetPadding(0, AndroidUiFactory.DpToPx(this, 6), 0, AndroidUiFactory.DpToPx(this, 10));
        card.AddView(_permissionStatusText);

        _overlayPermissionButton = AndroidUiFactory.CreateActionButton(this, "오버레이 권한 설정", Color.Rgb(30, 58, 138));
        _overlayPermissionButton.Click += (_, _) => StartActivity(AndroidUiFactory.CreateOverlayPermissionIntent(this));

        _runtimePermissionsButton = AndroidUiFactory.CreateActionButton(this, "오디오/알림 권한 요청", Color.Rgb(51, 65, 85));
        _runtimePermissionsButton.Click += (_, _) => RequestAudioAndNotificationPermissions();

        card.AddView(AndroidUiFactory.CreateTwoColumnRow(this, _overlayPermissionButton, _runtimePermissionsButton));

        _toggleServiceButton = AndroidUiFactory.CreateActionButton(this, "실시간 자막 시작", Color.Rgb(14, 165, 233));
        _toggleServiceButton.Click += (_, _) => OnToggleServiceClicked();
        card.AddView(_toggleServiceButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 12)
        });

        return card;
    }

    private LinearLayout BuildInferenceOptionsCard()
    {
        var card = AndroidUiFactory.CreateSectionCard(this);
        card.AddView(AndroidUiFactory.CreateSectionHeader(this, "오디오 소스 · 언어 · 성능 프리셋"));

        var (audioRow, audioSpinner) = AndroidUiFactory.CreateSpinnerRow(
            this, "오디오 소스 모드", AudioSourceLabels,
            pos => _host.UpdateRuntimePreferences(p => p with { AudioSource = (AudioSourceMode)pos }),
            () => _suppressUiEvents);
        _audioSourceSpinner = audioSpinner;
        card.AddView(audioRow);

        var (langRow, langSpinner) = AndroidUiFactory.CreateSpinnerRow(
            this, "원본 음성 언어 힌트", LanguageHintLabels,
            pos => _host.UpdateRuntimePreferences(p => p with { LanguageHint = (SpokenLanguageHint)pos }),
            () => _suppressUiEvents);
        _languageHintSpinner = langSpinner;
        card.AddView(langRow);

        var (displayRow, displaySpinner) = AndroidUiFactory.CreateSpinnerRow(
            this, "자막 표시 모드", DisplayModeLabels,
            pos => _host.UpdateStyleSettings(s => s with { DisplayMode = (SubtitleDisplayMode)pos }),
            () => _suppressUiEvents);
        _displayModeSpinner = displaySpinner;
        card.AddView(displayRow);

        var (presetRow, presetSpinner) = AndroidUiFactory.CreateSpinnerRow(
            this, "배터리 · 성능 프리셋", PresetLabels,
            pos => _host.UpdateRuntimePreferences(p => p with { Preset = (PerformancePreset)pos }),
            () => _suppressUiEvents);
        _presetSpinner = presetSpinner;
        card.AddView(presetRow);

        _soundEventSwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "사운드 이벤트 라벨 표시 ([음악]/[웃음]/[박수])",
            isChecked => _host.UpdateRuntimePreferences(p => p with { ShowSoundEventLabels = isChecked }),
            () => _suppressUiEvents);
        card.AddView(_soundEventSwitch);

        _profanitySwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "비속어 마스킹 필터 (중간 글자 * 처리)",
            isChecked => _host.UpdateRuntimePreferences(p => p with { MaskProfanity = isChecked }),
            () => _suppressUiEvents);
        card.AddView(_profanitySwitch);

        return card;
    }

    private LinearLayout BuildOverlayStyleCard()
    {
        var card = AndroidUiFactory.CreateSectionCard(this);
        card.AddView(AndroidUiFactory.CreateSectionHeader(this, "자막 오버레이 스타일 · Roll-up · 버블"));

        _dragModeSwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "위치 드래그 이동 모드 (더블탭 시 Roll-up 전환)",
            isChecked => _host.SetDragEditMode(isChecked),
            () => _suppressUiEvents);
        card.AddView(_dragModeSwitch);

        _rollUpSwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "Roll-up 누적 보기 (최근 최대 4줄)",
            isChecked => _host.UpdateStyleSettings(s => s with { IsRollUpMode = isChecked }),
            () => _suppressUiEvents);
        card.AddView(_rollUpSwitch);

        _bubbleSwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "최소화 플로팅 버블 모드 ('자막' 알약 축소)",
            isChecked => _host.UpdateStyleSettings(s => s with { IsMinimizedBubble = isChecked }),
            () => _suppressUiEvents);
        card.AddView(_bubbleSwitch);

        _fontSizeLabel = AndroidUiFactory.CreateTextView(this, "글자 크기: 20 sp", 13.5f, Color.Rgb(203, 213, 225));
        _fontSizeLabel.SetPadding(0, AndroidUiFactory.DpToPx(this, 6), 0, 0);
        card.AddView(_fontSizeLabel);

        _fontSizeSeekBar = new SeekBar(this)
        {
            Max = (int)(OverlayStyleSettings.MaxFontSizeSp - OverlayStyleSettings.MinFontSizeSp)
        };
        _fontSizeSeekBar.ProgressChanged += (_, e) =>
        {
            if (_suppressUiEvents || !e.FromUser)
            {
                return;
            }

            var updated = _host.UpdateStyleSettings(s => s with { FontSizeSp = OverlayStyleSettings.MinFontSizeSp + e.Progress });
            UpdateStyleLabels(updated);
        };
        card.AddView(_fontSizeSeekBar);

        _alphaLabel = AndroidUiFactory.CreateTextView(this, "배경 불투명도: 72%", 13.5f, Color.Rgb(203, 213, 225));
        _alphaLabel.SetPadding(0, AndroidUiFactory.DpToPx(this, 8), 0, 0);
        card.AddView(_alphaLabel);

        _alphaSeekBar = new SeekBar(this) { Max = OverlayStyleSettings.MaxBackgroundAlphaPercent };
        _alphaSeekBar.ProgressChanged += (_, e) =>
        {
            if (_suppressUiEvents || !e.FromUser)
            {
                return;
            }

            var updated = _host.UpdateStyleSettings(s => s with { BackgroundAlphaPercent = e.Progress });
            UpdateStyleLabels(updated);
        };
        card.AddView(_alphaSeekBar);
        return card;
    }

    private LinearLayout BuildGlossaryCard()
    {
        var card = AndroidUiFactory.CreateSectionCard(this);
        card.AddView(AndroidUiFactory.CreateSectionHeader(this, "사용자 정의 용어집 (고유명사 고정 번역)"));
        card.AddView(AndroidUiFactory.CreateTextView(
            this,
            "한 줄에 하나씩 '원문=고정번역어' 형식으로 입력합니다.",
            12f,
            Color.Rgb(148, 163, 184)));

        _glossaryEditText = new EditText(this)
        {
            Hint = "예:\nOpenAI=오픈AI\nKubernetes=쿠버네티스",
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine,
            Gravity = GravityFlags.Top | GravityFlags.Start,
            Background = AndroidUiFactory.CreateRoundedBackground(
                Color.Rgb(30, 41, 59),
                AndroidUiFactory.DpToPx(this, 10),
                Color.Rgb(51, 65, 85),
                AndroidUiFactory.DpToPx(this, 1))
        };
        _glossaryEditText.SetMinLines(3);
        _glossaryEditText.SetMaxLines(6);
        _glossaryEditText.SetTextSize(ComplexUnitType.Sp, 13f);
        _glossaryEditText.SetTextColor(Color.White);
        _glossaryEditText.SetHintTextColor(Color.Rgb(100, 116, 139));
        var editPad = AndroidUiFactory.DpToPx(this, 10);
        _glossaryEditText.SetPadding(editPad, editPad, editPad, editPad);
        card.AddView(_glossaryEditText, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 8)
        });

        var saveGlossaryBtn = AndroidUiFactory.CreateActionButton(this, "용어집 저장 및 즉시 적용", Color.Rgb(5, 150, 105));
        saveGlossaryBtn.Click += (_, _) =>
        {
            var raw = _glossaryEditText.Text ?? string.Empty;
            var parsed = SubtitleGlossary.Parse(raw);
            _host.UpdateRuntimePreferences(p => p with { GlossaryText = raw });
            Toast.MakeText(this, $"용어집 {parsed.Entries.Count}개 항목을 저장했습니다.", ToastLength.Short)?.Show();
        };
        card.AddView(saveGlossaryBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 8)
        });
        return card;
    }

    private LinearLayout BuildTranscriptHistoryCard()
    {
        var card = AndroidUiFactory.CreateSectionCard(this);
        _historyCountBadge = AndroidUiFactory.CreatePillBadge(this, "0 문장", Color.Rgb(51, 65, 85), Color.Rgb(226, 232, 240));
        card.AddView(AndroidUiFactory.CreateHeaderRow(
            this,
            AndroidUiFactory.CreateSectionHeader(this, "실시간 대본 히스토리"),
            _historyCountBadge));

        card.AddView(AndroidUiFactory.CreateTextView(
            this,
            "항목을 탭하면 클립보드에 복사됩니다. (.SRT 자막 파일 또는 이중 언어 .TXT 내보내기)",
            12f,
            Color.Rgb(148, 163, 184)));

        var exportSrtBtn = AndroidUiFactory.CreateActionButton(this, ".SRT 내보내기", Color.Rgb(2, 132, 199));
        exportSrtBtn.Click += (_, _) => LaunchTranscriptExportPicker(isSrt: true);

        var exportTxtBtn = AndroidUiFactory.CreateActionButton(this, ".TXT 내보내기", Color.Rgb(30, 64, 175));
        exportTxtBtn.Click += (_, _) => LaunchTranscriptExportPicker(isSrt: false);

        card.AddView(AndroidUiFactory.CreateTwoColumnRow(this, exportSrtBtn, exportTxtBtn, topMarginDp: 10));

        var clearBtn = AndroidUiFactory.CreateActionButton(this, "히스토리 비우기", Color.Rgb(71, 85, 105));
        clearBtn.Click += (_, _) =>
        {
            _host.HistoryStore.Clear();
            Toast.MakeText(this, "대본 히스토리를 비웠습니다.", ToastLength.Short)?.Show();
        };
        card.AddView(clearBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 6)
        });

        _historyListContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _historyListContainer.SetPadding(0, AndroidUiFactory.DpToPx(this, 10), 0, 0);
        card.AddView(_historyListContainer);
        return card;
    }

    private LinearLayout BuildModelManagerCard()
    {
        var card = AndroidUiFactory.CreateSectionCard(this);
        var headerCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        headerCol.AddView(AndroidUiFactory.CreateSectionHeader(this, "플러그인 AI 모델 매니저"));
        _storageStatusText = AndroidUiFactory.CreateTextView(this, "여유 저장 공간 계산 중...", 12.5f, Color.Rgb(148, 163, 184));
        headerCol.AddView(_storageStatusText);

        _refreshCatalogButton = AndroidUiFactory.CreateActionButton(this, "카탈로그 새로고침", Color.Rgb(51, 65, 85));
        _refreshCatalogButton.Click += (_, _) => _ = RefreshCatalogFromRemoteAsync();
        card.AddView(AndroidUiFactory.CreateHeaderRow(this, headerCol, _refreshCatalogButton));

        _modelsContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _modelsContainer.SetPadding(0, AndroidUiFactory.DpToPx(this, 12), 0, 0);
        card.AddView(_modelsContainer);
        return card;
    }

    private void BindInitialControls()
    {
        var style = _host.StyleSettings;
        var runtime = _host.RuntimePreferences;
        _suppressUiEvents = true;
        try
        {
            _audioSourceSpinner.SetSelection((int)runtime.AudioSource);
            _languageHintSpinner.SetSelection((int)runtime.LanguageHint);
            _displayModeSpinner.SetSelection((int)style.DisplayMode);
            _presetSpinner.SetSelection((int)runtime.Preset);

            _dragModeSwitch.Checked = style.IsDragEditMode;
            _rollUpSwitch.Checked = style.IsRollUpMode;
            _bubbleSwitch.Checked = style.IsMinimizedBubble;
            _soundEventSwitch.Checked = runtime.ShowSoundEventLabels;
            _profanitySwitch.Checked = runtime.MaskProfanity;

            _fontSizeSeekBar.Progress = (int)Math.Round(style.FontSizeSp - OverlayStyleSettings.MinFontSizeSp);
            _alphaSeekBar.Progress = style.BackgroundAlphaPercent;
            _glossaryEditText.Text = runtime.GlossaryText;
            UpdateStyleLabels(style);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void UpdateStyleLabels(OverlayStyleSettings style)
    {
        _fontSizeLabel.Text = $"글자 크기: {style.FontSizeSp:0} sp (원문 선표시 {style.PreviewFontSizeSp:0.0} sp)";
        _alphaLabel.Text = $"배경 불투명도: {style.BackgroundAlphaPercent}% (위치 X:{style.OffsetX}, Y:{style.OffsetY})";
    }

    private void RefreshPermissionAndRuntimeViews()
    {
        var hasOverlay = Settings.CanDrawOverlays(this);
        var hasRecordAudio = CheckSelfPermission(Manifest.Permission.RecordAudio) == Permission.Granted;
        var hasNotifications = !OperatingSystem.IsAndroidVersionAtLeast(33) ||
                               CheckSelfPermission(Manifest.Permission.PostNotifications) == Permission.Granted;

        _permissionStatusText.Text =
            $"오버레이 권한: {(hasOverlay ? "허용됨" : "필요")}  |  오디오 권한: {(hasRecordAudio ? "허용됨" : "필요")}  |  알림 권한: {(hasNotifications ? "허용됨" : "필요")}";

        AndroidUiFactory.ApplyButtonEnabledState(_overlayPermissionButton, !hasOverlay);
        AndroidUiFactory.ApplyButtonEnabledState(_runtimePermissionsButton, !(hasRecordAudio && hasNotifications));

        var isRunning = _host.IsRunning;
        var modeLabel = _host.RuntimePreferences.AudioSource == AudioSourceMode.Microphone ? "마이크 통역" : "내부 동영상";
        _runtimeStatusBadge.Text = isRunning ? $"실행 중 ({modeLabel})" : "대기 중";
        AndroidUiFactory.SetPillColor(
            this,
            _runtimeStatusBadge,
            isRunning ? Color.Rgb(6, 95, 70) : Color.Rgb(51, 65, 85),
            isRunning ? Color.Rgb(167, 243, 208) : Color.Rgb(226, 232, 240));

        _toggleServiceButton.Text = isRunning ? "실시간 자막 중지" : $"실시간 자막 시작 ({modeLabel})";
        AndroidUiFactory.SetButtonColor(this, _toggleServiceButton, isRunning ? Color.Rgb(220, 38, 38) : Color.Rgb(14, 165, 233));
    }

    private void RefreshDrmBanner(bool isDrmSuspected)
        => _drmWarningBanner.Visibility = isDrmSuspected ? ViewStates.Visible : ViewStates.Gone;

    private void RefreshFreeStorageLabel()
    {
        try
        {
            var freeBytes = _host.DiskSpaceProbe.GetAvailableFreeSpaceBytes(_host.ModelsRootDirectory);
            _storageStatusText.Text = $"여유 저장 공간: {FormatBytes(freeBytes)} (경로: files/models)";
        }
        catch (Exception ex)
        {
            _storageStatusText.Text = $"저장 공간 조회 실패: {ex.Message}";
        }
    }

    private void RenderTranscriptHistory()
    {
        var snapshot = _host.HistoryStore.GetSnapshot();
        _historyCountBadge.Text = $"{snapshot.Count} 문장";
        _historyListContainer.RemoveAllViews();

        if (snapshot.Count == 0)
        {
            _historyListContainer.AddView(AndroidUiFactory.CreateTextView(
                this, "아직 기록된 자막이 없습니다.", 12.5f, Color.Rgb(100, 116, 139)));
            return;
        }

        foreach (var entry in snapshot.TakeLast(MaxDisplayedHistoryRows).Reverse())
        {
            var rowText = FormatHistoryRowText(entry);
            var itemView = AndroidUiFactory.CreateTextView(this, rowText, 12.5f, Color.Rgb(226, 232, 240));
            itemView.Background = AndroidUiFactory.CreateRoundedBackground(
                Color.Rgb(26, 34, 46), AndroidUiFactory.DpToPx(this, 8));
            var pad = AndroidUiFactory.DpToPx(this, 8);
            itemView.SetPadding(pad, pad, pad, pad);
            itemView.Click += (_, _) => CopyToClipboard(rowText);

            _historyListContainer.AddView(itemView, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = AndroidUiFactory.DpToPx(this, 6)
            });
        }
    }

    private void CopyToClipboard(string text)
    {
        var clipboard = GetSystemService(ClipboardService) as global::Android.Content.ClipboardManager;
        if (clipboard is not null)
        {
            clipboard.PrimaryClip = ClipData.NewPlainText("GalaxyLiveSubtitle", text);
            Toast.MakeText(this, "클립보드에 복사했습니다.", ToastLength.Short)?.Show();
        }
    }

    private void LaunchTranscriptExportPicker(bool isSrt)
    {
        if (_host.HistoryStore.Count == 0)
        {
            Toast.MakeText(this, "내보낼 대본 히스토리가 없습니다.", ToastLength.Short)?.Show();
            return;
        }

        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(isSrt ? "application/x-subrip" : "text/plain");
        intent.PutExtra(Intent.ExtraTitle, $"galaxy_subtitle_{stamp}.{(isSrt ? "srt" : "txt")}");
#pragma warning disable CA1422
        StartActivityForResult(intent, isSrt ? RequestCodeExportSrt : RequestCodeExportTxt);
#pragma warning restore CA1422
    }

    private void HandleTranscriptExportResult(Result resultCode, Intent? data, bool isSrt)
    {
        var uri = resultCode == Result.Ok ? data?.Data : null;
        if (uri is null)
        {
            return;
        }

        try
        {
            var snapshot = _host.HistoryStore.GetSnapshot();
            var content = isSrt
                ? SubtitleTranscriptExporter.ExportSrt(snapshot)
                : SubtitleTranscriptExporter.ExportBilingualText(snapshot);

            using var stream = ContentResolver?.OpenOutputStream(uri)
                ?? throw new IOException("선택한 저장 경로를 열 수 없습니다.");
            using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            writer.Write(content);
            writer.Flush();

            Toast.MakeText(this, $"{(isSrt ? ".SRT" : ".TXT")} 파일로 {snapshot.Count}개 자막을 저장했습니다.", ToastLength.Short)?.Show();
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, $"대본 내보내기 실패: {ex.Message}", ToastLength.Long)?.Show();
        }
    }

    private void OnRuntimeStateChanged(object? sender, bool isRunning)
        => RunOnUiThread(() =>
        {
            RefreshPermissionAndRuntimeViews();
            RenderModelCards();
        });

    private void OnDrmSuspectedChanged(object? sender, bool isDrmSuspected)
        => RunOnUiThread(() => RefreshDrmBanner(isDrmSuspected));

    private void OnTranscriptHistoryChanged(object? sender, EventArgs e)
        => RunOnUiThread(RenderTranscriptHistory);

    private void OnHostStyleSettingsChanged(object? sender, OverlayStyleSettings updated)
    {
        RunOnUiThread(() =>
        {
            _suppressUiEvents = true;
            try
            {
                _dragModeSwitch.Checked = updated.IsDragEditMode;
                _rollUpSwitch.Checked = updated.IsRollUpMode;
                _bubbleSwitch.Checked = updated.IsMinimizedBubble;
                _displayModeSpinner.SetSelection((int)updated.DisplayMode);
                UpdateStyleLabels(updated);
            }
            finally
            {
                _suppressUiEvents = false;
            }
        });
    }

    private void OnHostRuntimePreferencesChanged(object? sender, SubtitleRuntimePreferences updated)
    {
        RunOnUiThread(() =>
        {
            _suppressUiEvents = true;
            try
            {
                _audioSourceSpinner.SetSelection((int)updated.AudioSource);
                _languageHintSpinner.SetSelection((int)updated.LanguageHint);
                _presetSpinner.SetSelection((int)updated.Preset);
                _soundEventSwitch.Checked = updated.ShowSoundEventLabels;
                _profanitySwitch.Checked = updated.MaskProfanity;
            }
            finally
            {
                _suppressUiEvents = false;
            }

            RefreshPermissionAndRuntimeViews();
        });
    }

    private void OnToggleServiceClicked()
    {
        if (_host.IsRunning)
        {
            StartService(AudioCaptureForegroundService.CreateStopIntent(this));
            return;
        }

        if (!Settings.CanDrawOverlays(this))
        {
            Toast.MakeText(this, "먼저 '다른 앱 위에 표시' 권한을 허용해 주세요.", ToastLength.Short)?.Show();
            StartActivity(AndroidUiFactory.CreateOverlayPermissionIntent(this));
            return;
        }

        if (!_host.HasRequiredModelsInstalled)
        {
            Toast.MakeText(this, "VAD/STT/번역 모델을 설치하거나 보안 폴더에서 임포트해 주세요.", ToastLength.Long)?.Show();
            return;
        }

        if (_host.RuntimePreferences.AudioSource == AudioSourceMode.Microphone)
        {
            if (CheckSelfPermission(Manifest.Permission.RecordAudio) != Permission.Granted)
            {
                Toast.MakeText(this, "마이크 통역 모드를 위해 오디오 권한을 허용해 주세요.", ToastLength.Short)?.Show();
                RequestAudioAndNotificationPermissions();
                return;
            }

            StartForegroundService(AudioCaptureForegroundService.CreateStartMicrophoneIntent(this));
            return;
        }

        StartActivity(new Intent(this, typeof(MediaProjectionTrampolineActivity)));
    }

    private void RequestAudioAndNotificationPermissions()
    {
        var required = new List<string> { Manifest.Permission.RecordAudio };
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            required.Add(Manifest.Permission.PostNotifications);
        }

        RequestPermissions([.. required], RequestCodeRuntimePermissions);
    }

    private async Task InitializeModelCatalogAsync()
    {
        try
        {
            await _host.TryAutoActivateInstalledModelsAsync().ConfigureAwait(false);
            _manifest = await _host.LoadCatalogAsync().ConfigureAwait(false);
            _installedModels = await _host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);

            RunOnUiThread(() =>
            {
                RefreshFreeStorageLabel();
                RenderModelCards();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() => Toast.MakeText(this, $"카탈로그 초기화 오류: {ex.Message}", ToastLength.Long)?.Show());
        }
    }

    private async Task RefreshCatalogFromRemoteAsync()
    {
        RunOnUiThread(() => AndroidUiFactory.ApplyButtonEnabledState(_refreshCatalogButton, false));
        try
        {
            _manifest = await _host.RefreshCatalogAsync().ConfigureAwait(false);
            _installedModels = await _host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);
            RunOnUiThread(() =>
            {
                RenderModelCards();
                Toast.MakeText(this, "모델 카탈로그를 최신화했습니다.", ToastLength.Short)?.Show();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() => Toast.MakeText(this, $"원격 카탈로그 갱신 실패 (내장 카탈로그 유지): {ex.Message}", ToastLength.Long)?.Show());
        }
        finally
        {
            RunOnUiThread(() => AndroidUiFactory.ApplyButtonEnabledState(_refreshCatalogButton, true));
        }
    }

    private void RenderModelCards()
    {
        _modelsContainer.RemoveAllViews();
        _downloadProgressViews.Clear();

        if (_manifest is null || _manifest.Models.Count == 0)
        {
            _modelsContainer.AddView(AndroidUiFactory.CreateTextView(this, "표시할 모델 카탈로그가 없습니다.", 13f, Color.Rgb(148, 163, 184)));
            return;
        }

        var cards = ModelCatalogPresenter.BuildCards(
            catalogModels: _manifest.Models,
            installedModels: _installedModels,
            activeSelection: _host.ActiveSelection,
            activeDownloads: _activeDownloads,
            isPipelineRunning: _host.IsRunning);

        ModelCategory? currentGroup = null;
        foreach (var card in cards)
        {
            if (currentGroup != card.Descriptor.Category)
            {
                currentGroup = card.Descriptor.Category;
                var groupTitle = currentGroup switch
                {
                    ModelCategory.Vad => "VAD (음성 활동 감지)",
                    ModelCategory.Stt => "STT (다국어 음성 인식)",
                    ModelCategory.Mt => "MT (실시간 번역 LLM · Vulkan GPU 가속)",
                    ModelCategory.Omni => "OMNI (통합 음성-번역)",
                    _ => currentGroup.Value.ToString()
                };
                var groupView = AndroidUiFactory.CreateTextView(this, groupTitle, 13f, Color.Rgb(56, 189, 248), bold: true);
                groupView.SetPadding(0, AndroidUiFactory.DpToPx(this, 10), 0, AndroidUiFactory.DpToPx(this, 6));
                _modelsContainer.AddView(groupView);
            }

            _modelsContainer.AddView(BuildModelCardView(card));
        }
    }

    private View BuildModelCardView(ModelCardViewState card)
    {
        var descriptor = card.Descriptor;
        var container = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            Background = AndroidUiFactory.CreateRoundedBackground(
                Color.Rgb(26, 34, 46),
                AndroidUiFactory.DpToPx(this, 12),
                strokeColor: Color.Rgb(51, 65, 85),
                strokeWidthPx: AndroidUiFactory.DpToPx(this, 1))
        };
        var pad = AndroidUiFactory.DpToPx(this, 12);
        container.SetPadding(pad, pad, pad, pad);
        container.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = AndroidUiFactory.DpToPx(this, 10)
        };

        var (badgeBg, badgeFg) = card.Status switch
        {
            ModelInstallStatus.Active => (Color.Rgb(6, 95, 70), Color.Rgb(167, 243, 208)),
            ModelInstallStatus.Installed => (Color.Rgb(30, 58, 138), Color.Rgb(191, 219, 254)),
            ModelInstallStatus.Downloading => (Color.Rgb(120, 53, 15), Color.Rgb(253, 230, 138)),
            _ => (Color.Rgb(51, 65, 85), Color.Rgb(203, 213, 225))
        };
        container.AddView(AndroidUiFactory.CreateHeaderRow(
            this,
            AndroidUiFactory.CreateTextView(this, $"{descriptor.DisplayName}  v{descriptor.Version}", 15f, Color.White, bold: true),
            AndroidUiFactory.CreatePillBadge(this, card.StatusBadgeText, badgeBg, badgeFg)));

        var gpuSummary = descriptor.RecommendedGpuLayerCount > 0
            ? $"권장 GPU 레이어: {descriptor.RecommendedGpuLayerCount}"
            : "CPU/NPU 경량 추론";
        var companionNote = card.RequiresCompanionFiles
            ? $" · 보조 파일: {string.Join(", ", descriptor.CompanionFiles.Select(static c => c.FileName))}"
            : string.Empty;
        var metaText = AndroidUiFactory.CreateTextView(
            this,
            $"크기: {FormatBytes(descriptor.TotalRequiredBytes)} · {descriptor.EngineType} · {gpuSummary}{companionNote}",
            12f,
            Color.Rgb(148, 163, 184));
        metaText.SetPadding(0, AndroidUiFactory.DpToPx(this, 4), 0, AndroidUiFactory.DpToPx(this, 8));
        container.AddView(metaText);

        var progressBar = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max = 100,
            Progress = card.ActiveProgress is not null ? (int)Math.Round(card.ActiveProgress.Percentage) : 0,
            Visibility = card.Status == ModelInstallStatus.Downloading ? ViewStates.Visible : ViewStates.Gone
        };
        var progressLabel = AndroidUiFactory.CreateTextView(
            this,
            card.ActiveProgress is not null ? FormatProgressText(card.ActiveProgress) : string.Empty,
            11.5f,
            Color.Rgb(253, 230, 138));
        progressLabel.Visibility = card.Status == ModelInstallStatus.Downloading ? ViewStates.Visible : ViewStates.Gone;
        container.AddView(progressBar);
        container.AddView(progressLabel);
        _downloadProgressViews[descriptor.Id] = (progressBar, progressLabel);

        var downloadBtn = AndroidUiFactory.CreateActionButton(this, "다운로드", Color.Rgb(2, 132, 199));
        AndroidUiFactory.ApplyButtonEnabledState(downloadBtn, card.CanDownload);
        downloadBtn.Click += (_, _) => _ = ExecuteModelTransferAsync(
            descriptor,
            progress => _host.ModelManager.DownloadModelAsync(descriptor, progress),
            successMessage: $"'{descriptor.DisplayName}' 설치가 완료되었습니다.",
            failurePrefix: $"다운로드 실패 ({descriptor.DisplayName})");

        var safBtn = AndroidUiFactory.CreateActionButton(this, "보안 폴더/로컬 임포트 (SAF)", Color.Rgb(71, 85, 105));
        AndroidUiFactory.ApplyButtonEnabledState(safBtn, card.CanImportSaf);
        safBtn.Click += (_, _) => StartSafImportFlow(descriptor);
        container.AddView(AndroidUiFactory.CreateTwoColumnRow(this, downloadBtn, safBtn, topMarginDp: 8));

        var activateBtn = AndroidUiFactory.CreateActionButton(this, "Hot-Swap 활성화", Color.Rgb(5, 150, 105));
        AndroidUiFactory.ApplyButtonEnabledState(activateBtn, card.CanActivateHotSwap);
        activateBtn.Click += (_, _) =>
        {
            if (card.InstalledRecord is not null)
            {
                _ = ActivateModelHotSwapAsync(card.InstalledRecord, descriptor);
            }
        };

        var deleteBtn = AndroidUiFactory.CreateActionButton(this, "삭제", Color.Rgb(185, 28, 28));
        AndroidUiFactory.ApplyButtonEnabledState(deleteBtn, card.CanDelete);
        deleteBtn.Click += (_, _) =>
        {
            if (card.InstalledRecord is not null)
            {
                _ = DeleteInstalledModelAsync(card.InstalledRecord);
            }
        };
        container.AddView(AndroidUiFactory.CreateTwoColumnRow(this, activateBtn, deleteBtn, topMarginDp: 6));

        return container;
    }

    private async Task ExecuteModelTransferAsync(
        ModelDescriptor descriptor,
        Func<IProgress<DownloadProgress>, Task> transferOperation,
        string successMessage,
        string failurePrefix)
    {
        _activeDownloads[descriptor.Id] = new DownloadProgress(
            descriptor.Id,
            descriptor.FileName,
            0,
            descriptor.TotalRequiredBytes,
            0,
            DownloadPhase.CheckingStorage);
        RunOnUiThread(RenderModelCards);

        var progress = new Progress<DownloadProgress>(p =>
        {
            RunOnUiThread(() =>
            {
                _activeDownloads[descriptor.Id] = p;
                if (_downloadProgressViews.TryGetValue(descriptor.Id, out var views))
                {
                    views.Bar.Visibility = ViewStates.Visible;
                    views.Bar.Progress = Math.Clamp((int)Math.Round(p.Percentage), 0, 100);
                    views.Label.Visibility = ViewStates.Visible;
                    views.Label.Text = FormatProgressText(p);
                }
            });
        });

        try
        {
            await transferOperation(progress).ConfigureAwait(false);
            _installedModels = await _host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);
            await _host.TryAutoActivateInstalledModelsAsync().ConfigureAwait(false);

            RunOnUiThread(() =>
            {
                _activeDownloads.Remove(descriptor.Id);
                RefreshFreeStorageLabel();
                RenderModelCards();
                Toast.MakeText(this, successMessage, ToastLength.Short)?.Show();
            });
        }
        catch (Exception ex)
        {
            var readableError = FormatTransferError(ex);
            RunOnUiThread(() =>
            {
                _activeDownloads.Remove(descriptor.Id);
                RefreshFreeStorageLabel();
                _storageStatusText.Text = $"{_storageStatusText.Text}\n최근 오류: {readableError}";
                RenderModelCards();
                Toast.MakeText(this, $"{failurePrefix}: {readableError}", ToastLength.Long)?.Show();
            });
        }
    }

    private static string FormatTransferError(Exception ex) => ex switch
    {
        InsufficientStorageException storage =>
            $"저장 공간 부족 (필요: {FormatBytes(storage.RequiredBytes)}, 사용 가능: {FormatBytes(storage.AvailableBytes)})",
        ModelIntegrityException integrity =>
            $"SHA-256 무결성 검증 실패 ({integrity.FileName}). 네트워크 안정 후 다시 시도해 주세요.",
        HttpRequestException http =>
            $"네트워크 다운로드 오류 ({http.StatusCode?.ToString() ?? "연결 실패"}): {http.Message}",
        System.OperationCanceledException =>
            "다운로드가 취소되었습니다.",
        _ => ex.Message
    };

    private void StartSafImportFlow(ModelDescriptor descriptor)
    {
        _pendingSafImport = new PendingSafImportSession(descriptor);
        Toast.MakeText(this, $"주 모델 파일({descriptor.FileName})을 선택해 주세요.", ToastLength.Short)?.Show();
        LaunchSafDocumentPicker();
    }

    private void LaunchSafDocumentPicker()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
#pragma warning disable CA1422
        StartActivityForResult(intent, RequestCodeSafDocument);
#pragma warning restore CA1422
    }

    private void HandleSafPickerResult(Result resultCode, Intent? data)
    {
        var session = _pendingSafImport;
        if (session is null)
        {
            return;
        }

        var uriString = resultCode == Result.Ok ? data?.Data?.ToString() : null;
        if (string.IsNullOrWhiteSpace(uriString))
        {
            _pendingSafImport = null;
            Toast.MakeText(this, "SAF 모델 임포트가 취소되었습니다.", ToastLength.Short)?.Show();
            return;
        }

        if (string.IsNullOrWhiteSpace(session.PrimaryContentUri))
        {
            session.PrimaryContentUri = uriString;
        }
        else if (session.NextCompanionIndex < session.Descriptor.CompanionFiles.Count)
        {
            var companion = session.Descriptor.CompanionFiles[session.NextCompanionIndex];
            session.CompanionUris[companion.FileName] = uriString;
            session.NextCompanionIndex++;
        }

        if (session.NextCompanionIndex < session.Descriptor.CompanionFiles.Count)
        {
            var nextCompanion = session.Descriptor.CompanionFiles[session.NextCompanionIndex];
            Toast.MakeText(this, $"보조 파일({nextCompanion.FileName})을 추가로 선택해 주세요.", ToastLength.Long)?.Show();
            LaunchSafDocumentPicker();
            return;
        }

        _pendingSafImport = null;
        _ = ExecuteModelTransferAsync(
            session.Descriptor,
            progress => _host.ModelManager.ImportModelFromSafAsync(
                session.Descriptor,
                session.PrimaryContentUri!,
                session.CompanionUris.Count > 0 ? session.CompanionUris : null,
                progress),
            successMessage: $"'{session.Descriptor.DisplayName}' SAF 임포트 완료!",
            failurePrefix: "SAF 임포트 실패");
    }

    private async Task ActivateModelHotSwapAsync(InstalledModelRecord record, ModelDescriptor descriptor)
    {
        try
        {
            await _host.ActivateAndPersistModelAsync(record, descriptor).ConfigureAwait(false);
            RunOnUiThread(() =>
            {
                RenderModelCards();
                Toast.MakeText(this, $"'{descriptor.DisplayName}' Hot-Swap 활성화 완료", ToastLength.Short)?.Show();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() => Toast.MakeText(this, $"모델 Hot-Swap 실패: {ex.Message}", ToastLength.Long)?.Show());
        }
    }

    private async Task DeleteInstalledModelAsync(InstalledModelRecord record)
    {
        try
        {
            var deleted = await _host.DeleteInstalledModelAsync(record).ConfigureAwait(false);
            _installedModels = await _host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);
            RunOnUiThread(() =>
            {
                RefreshPermissionAndRuntimeViews();
                RefreshFreeStorageLabel();
                RenderModelCards();
                Toast.MakeText(
                    this,
                    deleted ? $"'{record.ModelId}' 언로드 및 삭제 완료" : "삭제할 모델을 찾지 못했습니다.",
                    ToastLength.Short)?.Show();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() => Toast.MakeText(this, $"모델 삭제 오류: {ex.Message}", ToastLength.Long)?.Show());
        }
    }

    private static string FormatHistoryRowText(SubtitleTranscriptEntry entry)
    {
        var stamp = $"{(int)entry.StartOffset.TotalHours:00}:{entry.StartOffset.Minutes:00}:{entry.StartOffset.Seconds:00}";
        var hasKorean = !string.IsNullOrWhiteSpace(entry.TranslatedKoreanText);
        var hasSource = !string.IsNullOrWhiteSpace(entry.SourceText);

        if (hasKorean && hasSource)
        {
            return $"[{stamp}] {entry.TranslatedKoreanText}\n({entry.SourceText})";
        }

        return $"[{stamp}] {(hasKorean ? entry.TranslatedKoreanText : entry.SourceText)}";
    }

    private static string FormatBytes(long bytes)
    {
        const double gb = 1024d * 1024d * 1024d;
        const double mb = 1024d * 1024d;
        return bytes >= gb ? $"{bytes / gb:0.00} GB" : $"{bytes / mb:0.0} MB";
    }

    private static string FormatProgressText(DownloadProgress progress)
    {
        var phaseLabel = progress.Phase switch
        {
            DownloadPhase.CheckingStorage => "저장 공간 확인 중",
            DownloadPhase.Downloading => "스트리밍 수신 중",
            DownloadPhase.VerifyingHash => "SHA-256 무결성 검증 중",
            DownloadPhase.MovingAtomically => "원자적 배치 중",
            DownloadPhase.Completed => "완료",
            _ => progress.Phase.ToString()
        };

        return $"{phaseLabel}: {progress.FileName} ({progress.Percentage:0.0}%)";
    }

    private sealed class PendingSafImportSession(ModelDescriptor descriptor)
    {
        public ModelDescriptor Descriptor { get; } = descriptor;
        public string? PrimaryContentUri { get; set; }
        public Dictionary<string, string> CompanionUris { get; } = new(StringComparer.Ordinal);
        public int NextCompanionIndex { get; set; }
    }
}
