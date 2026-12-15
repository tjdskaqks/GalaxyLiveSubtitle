using System.Text;
using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Provider;
using Android.Runtime;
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
using GalaxyLiveSubtitle.Core.Services;
using GalaxyLiveSubtitle.Core.Transcript;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Activities;

/// <summary>
/// Samsung One UI OLED-dark 4-tab control panel grounded in CHI/ASSETS/MobileHCI/PAIR research:
/// - Tab 0 (홈): AI Hero Header, Progressive Readiness Checklist, DRM Alert, Connected Button Group Quick Controls
/// - Tab 1 (스타일): Top Viewing Area Live WYSIWYG Subtitle Preview, WCAG Theme/Safe-Zone/Bilingual-Order Presets, Sliders
/// - Tab 2 (모델): Storage Summary, 3 Plain-Language Scenario Bundles (1-tap install+Hot-Swap), Category Chips and Contextual Cards
/// - Tab 3 (대본·고급): Live Transcript History (.SRT/.TXT), Custom Glossary, Sound/Profanity Filters
/// - Bottom Thumb Zone: Sticky State-Driven Contextual Primary CTA Dock + 4-Tab Navigation Bar (>=48dp targets, semantic haptics).
/// </summary>
[Activity(
    Name = "com.galaxylivesubtitle.app.SettingsActivity",
    Label = "@string/app_name",
    MainLauncher = true,
    Exported = true,
    WindowSoftInputMode = SoftInput.AdjustResize,
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar")]
public sealed class SettingsActivity : Activity
{
    private const int RequestCodeRuntimePermissions = 7001;
    private const int RequestCodeSafDocument = 7002;
    private const int RequestCodeExportSrt = 7003;
    private const int RequestCodeExportTxt = 7004;
    private const int RequestCodeSafExportTree = 7005;
    private const int RequestCodeSafImportTree = 7006;
    private const int MaxDisplayedHistoryRows = 25;

    private const int TabHome = 0;
    private const int TabStyle = 1;
    private const int TabModels = 2;
    private const int TabAdvanced = 3;

    private static readonly string[] TabLabels = ["홈", "스타일", "모델", "대본·고급"];
    private static readonly string[] AudioSourceOptions = ["내부 동영상", "마이크 통역"];
    private static readonly string[] LanguageHintOptions = ["자동 감지", "영어", "일본어", "중국어", "한국어"];
    private static readonly string[] PresetOptions = ["초고속", "균형", "고품질"];
    private static readonly string[] DisplayModeOptions = ["이중 언어", "번역만", "원문만"];
    private static readonly string[] BilingualOrderOptions = ["번역 한국어 상단", "원문 상단 (학습)"];
    private static readonly string[] ThemePresetOptions = ["시네마 스크림 AAA", "소프트 투과 AA+", "클린 외곽선", "고대비 옐로우"];
    private static readonly string[] PositionPresetOptions = ["숏폼 안전 (릴스·쇼츠)", "일반 영상 하단", "상단 고정"];
    private static readonly string[] ModelCategoryFilterOptions = ["전체", "VAD", "STT", "번역(MT)"];

    private SubtitleRuntimeHost _host = null!;
    private readonly ActiveDownloadTracker _activeDownloads = new();
    private readonly Dictionary<string, (ProgressBar Bar, TextView Label)> _downloadProgressViews = new(StringComparer.OrdinalIgnoreCase);

    private ModelsManifest? _manifest;
    private IReadOnlyList<InstalledModelRecord> _installedModels = [];
    private PendingSafImportSession? _pendingSafImport;
    private bool _suppressUiEvents;
    private volatile bool _isBatchPresetInstalling;
    private bool _isKnoxTransferBusy;
    private int _activeTabIndex = TabHome;
    private ModelCategory? _selectedModelCategoryFilter;
    private PrimaryCtaAction _currentPrimaryCtaAction = PrimaryCtaAction.StartSubtitles;

    // Shell navigation & sticky thumb-zone CTA (Edge-to-Edge WindowInsets aware)
    private LinearLayout _shellRoot = null!;
    private LinearLayout _scrollHost = null!;
    private LinearLayout _bottomNavWrapper = null!;
    private ShellWindowInsetsListener? _windowInsetsListener;
    private int _lastInsetLeft = -1;
    private int _lastInsetTop = -1;
    private int _lastInsetRight = -1;
    private int _lastInsetBottom = -1;
    private ScrollView _contentScrollView = null!;
    private readonly LinearLayout[] _tabPanels = new LinearLayout[4];
    private readonly TextView[] _tabButtons = new TextView[4];
    private readonly FrameLayout[] _tabPills = new FrameLayout[4];
    private readonly ImageView[] _tabIcons = new ImageView[4];
    private static readonly int[] TabIconResources =
    [
        Resource.Drawable.ic_lucide_home,
        Resource.Drawable.ic_lucide_captions,
        Resource.Drawable.ic_lucide_cpu,
        Resource.Drawable.ic_lucide_sliders_horizontal
    ];
    private TextView _ctaSupportingHint = null!;
    private Button _primaryCtaButton = null!;

    // Tab 0: Home
    private TextView _runtimeStatusBadge = null!;
    private LinearLayout _readinessChecklistContainer = null!;
    private LinearLayout _drmWarningBanner = null!;
    private Action<int> _setViewingProfileSelection = null!;
    private TextView _viewingProfileDescView = null!;
    private Button _viewingProfileModelCta = null!;
    private Action<int> _setAudioSourceSelection = null!;
    private Action<int> _setLanguageHintSelection = null!;
    private Action<int> _setPresetSelection = null!;
    private Switch _autoFallbackSwitch = null!;
    private Switch _micBoostSwitch = null!;

    // Tab 1: Style & Live WYSIWYG Preview
    private LinearLayout _previewSubtitleBox = null!;
    private OutlinedSubtitleTextView _previewPrimaryLine = null!;
    private OutlinedSubtitleTextView _previewSecondaryLine = null!;
    private TextView _previewZoneBadge = null!;
    private Action<int> _setThemePresetSelection = null!;
    private Action<int> _setPositionPresetSelection = null!;
    private Action<int> _setBilingualOrderSelection = null!;
    private Action<int> _setDisplayModeSelection = null!;
    private Switch _dragModeSwitch = null!;
    private Switch _rollUpSwitch = null!;
    private Switch _bubbleSwitch = null!;
    private TextView _fontSizeLabel = null!;
    private SeekBar _fontSizeSeekBar = null!;
    private TextView _alphaLabel = null!;
    private SeekBar _alphaSeekBar = null!;

    // Tab 2: Models
    private TextView _storageStatusText = null!;
    private ProgressBar _storageUsageBar = null!;
    private Button _refreshCatalogButton = null!;
    private Button _exportModelsButton = null!;
    private Button _batchImportModelsButton = null!;
    private Button _singleSafImportButton = null!;
    private ProgressBar _knoxTransferProgressBar = null!;
    private TextView _knoxTransferStatusLabel = null!;
    private LinearLayout _presetBundlesContainer = null!;
    private LinearLayout _modelsContainer = null!;

    // Tab 3: Transcript, Glossary & Filters
    private TextView _historyCountBadge = null!;
    private LinearLayout _historyListContainer = null!;
    private EditText _glossaryEditText = null!;
    private Switch _soundEventSwitch = null!;
    private Switch _profanitySwitch = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _host = SubtitleRuntimeHost.GetOrCreate(this);

        BuildUi();
        ConfigureDarkSystemBars();
        BindInitialControls();
        SelectTab(TabHome, withHaptic: false);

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
        RefreshReadinessAndRuntimeViews();
        RefreshDrmBanner(_host.DrmSilenceMonitor.IsDrmSuspected);
        RenderTranscriptHistory();
        RefreshStorageSummary();
        UpdateLiveStylePreview(_host.StyleSettings);
    }

    protected override void OnDestroy()
    {
        _host.RuntimeStateChanged -= OnRuntimeStateChanged;
        _host.StyleSettingsChanged -= OnHostStyleSettingsChanged;
        _host.RuntimePreferencesChanged -= OnHostRuntimePreferencesChanged;
        _host.HistoryStore.Changed -= OnTranscriptHistoryChanged;
        _host.DrmSilenceMonitor.DrmSuspectedChanged -= OnDrmSuspectedChanged;

        _shellRoot?.SetOnApplyWindowInsetsListener(null);
        _windowInsetsListener?.Dispose();
        _windowInsetsListener = null;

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
            case RequestCodeSafExportTree:
                HandleSafExportTreeResult(resultCode, data);
                break;
            case RequestCodeSafImportTree:
                HandleSafImportTreeResult(resultCode, data);
                break;
        }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == RequestCodeRuntimePermissions)
        {
            RefreshReadinessAndRuntimeViews();
        }
    }

    private void ConfigureDarkSystemBars()
    {
        try
        {
            var window = Window;
            if (window is null)
            {
                return;
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                // Defer InsetsController access until DecorView is attached (prevents PhoneWindow.getInsetsController() NPE on Samsung One UI).
                var decorView = window.DecorView;
                decorView?.Post(() =>
                {
                    try
                    {
                        if (OperatingSystem.IsAndroidVersionAtLeast(30) && !IsDestroyed && !IsFinishing)
                        {
                            // Keep white status/navigation bar icons on OLED dark canvas (APPEARANCE_LIGHT_STATUS_BARS=8 | NAVIGATION_BARS=16)
                            window.InsetsController?.SetSystemBarsAppearance(0, 8 | 16);
                        }
                    }
                    catch (Exception ex)
                    {
                        global::Android.Util.Log.Warn("SettingsActivity", $"Deferred InsetsController update skipped: {ex.Message}");
                    }
                });
            }

            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
            {
#pragma warning disable CA1422
                window.SetStatusBarColor(AndroidUiFactory.CanvasOledBlack);
                window.SetNavigationBarColor(Color.Rgb(8, 11, 18));
#pragma warning restore CA1422
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("SettingsActivity", $"ConfigureDarkSystemBars skipped: {ex.Message}");
        }
    }

    private void BuildUi()
    {
        _shellRoot = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _shellRoot.SetBackgroundColor(AndroidUiFactory.CanvasOledBlack);

        _contentScrollView = new ScrollView(this) { FillViewport = true };
        _contentScrollView.SetBackgroundColor(AndroidUiFactory.CanvasOledBlack);

        _scrollHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var outerPad = AndroidUiFactory.DpToPx(this, 16);
        _scrollHost.SetPadding(outerPad, AndroidUiFactory.DpToPx(this, 16), outerPad, AndroidUiFactory.DpToPx(this, 24));

        _tabPanels[TabHome] = BuildHomeTab();
        _tabPanels[TabStyle] = BuildStyleTab();
        _tabPanels[TabModels] = BuildModelsTab();
        _tabPanels[TabAdvanced] = BuildAdvancedTab();

        for (var i = 0; i < _tabPanels.Length; i++)
        {
            _scrollHost.AddView(_tabPanels[i], new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent));
        }

        _contentScrollView.AddView(_scrollHost);
        _shellRoot.AddView(_contentScrollView, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            0,
            1f));

        // Sticky Bottom Primary CTA Dock (Thumb Zone — Hoober 2013 / CHI '14 / One UI Interaction Area)
        _shellRoot.AddView(BuildStickyPrimaryCtaDock());

        // Bottom 4-Tab One UI / Material 3 Navigation Bar
        _bottomNavWrapper = BuildBottomNavigationBar();
        _shellRoot.AddView(_bottomNavWrapper);

        // SetContentView first so DecorView/Window hierarchy exists before attaching Edge-to-Edge WindowInsets listener.
        SetContentView(_shellRoot);

        // Android 15/16 Edge-to-Edge WindowInsets: keep top content clear of status bar/cutout
        // and lift bottom navigation bar cleanly ABOVE Samsung 3-button / gesture bar & IME keyboard.
        _windowInsetsListener = new ShellWindowInsetsListener(this);
        _shellRoot.SetOnApplyWindowInsetsListener(_windowInsetsListener);
        _shellRoot.RequestApplyInsets();
    }

    private void ApplySystemBarInsets(int left, int top, int right, int bottom)
    {
        if (_shellRoot is null || _scrollHost is null || _bottomNavWrapper is null)
        {
            return;
        }

        if (left == _lastInsetLeft && top == _lastInsetTop && right == _lastInsetRight && bottom == _lastInsetBottom)
        {
            return;
        }

        _lastInsetLeft = left;
        _lastInsetTop = top;
        _lastInsetRight = right;
        _lastInsetBottom = bottom;

        var outerPad = AndroidUiFactory.DpToPx(this, 16);
        _shellRoot.SetPadding(left, 0, right, 0);
        _scrollHost.SetPadding(outerPad, top + AndroidUiFactory.DpToPx(this, 12), outerPad, AndroidUiFactory.DpToPx(this, 24));
        _bottomNavWrapper.SetPadding(0, 0, 0, bottom + AndroidUiFactory.DpToPx(this, 6));
    }

    private LinearLayout BuildHomeTab()
    {
        var tab = new LinearLayout(this) { Orientation = Orientation.Vertical };

        _runtimeStatusBadge = AndroidUiFactory.CreatePillBadge(this, "대기 중", Color.Rgb(51, 65, 85), Color.Rgb(226, 232, 240));
        tab.AddView(BuildBrandedHeroHeader());

        // Progressive Readiness Checklist Focus Block
        _readinessChecklistContainer = AndroidUiFactory.CreateSectionCard(this);
        tab.AddView(_readinessChecklistContainer);

        // DRM Silence Alert Banner
        _drmWarningBanner = BuildDrmWarningBanner();
        tab.AddView(_drmWarningBanner);

        // 1-Tap Viewing Profile Focus Block (Everyday Secret Mode / Japanese / Reels / Live)
        tab.AddView(BuildViewingProfileCard());

        // Quick Controls Focus Block (Connected Button Groups & Choice Chips replacing Spinners)
        var controlsCard = AndroidUiFactory.CreateSectionCard(this);
        controlsCard.AddView(AndroidUiFactory.CreateSectionHeader(this, "빠른 실행 · 음성 설정"));

        var (audioGroup, setAudio) = AndroidUiFactory.CreateConnectedButtonGroup(
            this,
            "오디오 소스",
            AudioSourceOptions,
            (int)_host.RuntimePreferences.AudioSource,
            pos =>
            {
                _host.UpdateRuntimePreferences(p => p with { AudioSource = (AudioSourceMode)pos });
                RefreshReadinessAndRuntimeViews();
            },
            () => _suppressUiEvents);
        _setAudioSourceSelection = setAudio;
        controlsCard.AddView(audioGroup);

        var (langChips, setLang) = AndroidUiFactory.CreateScrollableChipRow(
            this,
            "원본 음성 언어 힌트 (일본어 영상은 '일본어', 릴스는 '한국어' 고정 추천)",
            LanguageHintOptions,
            (int)_host.RuntimePreferences.LanguageHint,
            pos =>
            {
                _host.UpdateRuntimePreferences(p => p with { LanguageHint = (SpokenLanguageHint)pos });
                UpdateLiveStylePreview(_host.StyleSettings);
            },
            () => _suppressUiEvents);
        _setLanguageHintSelection = setLang;
        controlsCard.AddView(langChips);

        var (presetGroup, setPreset) = AndroidUiFactory.CreateConnectedButtonGroup(
            this,
            "성능 · 배터리 프리셋",
            PresetOptions,
            (int)_host.RuntimePreferences.Preset,
            pos => _host.UpdateRuntimePreferences(p => p with { Preset = (PerformancePreset)pos }),
            () => _suppressUiEvents);
        _setPresetSelection = setPreset;
        controlsCard.AddView(presetGroup);

        _autoFallbackSwitch = AndroidUiFactory.CreateToggleSwitch(
            this,
            "비밀모드·삼성 비디오·DRM 자동 마이크 전환",
            isChecked => _host.UpdateRuntimePreferences(p => p with { AutoFallbackToMicrophone = isChecked }),
            () => _suppressUiEvents);
        controlsCard.AddView(_autoFallbackSwitch);

        _micBoostSwitch = AndroidUiFactory.CreateToggleSwitch(
            this,
            "스피커 수음 자동 증폭 (비밀모드 작은 볼륨 보정)",
            isChecked => _host.UpdateRuntimePreferences(p => p with { MicrophoneSpeakerBoost = isChecked }),
            () => _suppressUiEvents);
        controlsCard.AddView(_micBoostSwitch);

        controlsCard.AddView(AndroidUiFactory.CreateTextView(
            this,
            "평상시 삼성 브라우저 비밀모드를 자주 쓴다면 위 '🔒 비밀모드·일본어' 프로필을 선택한 뒤 갤럭시 빠른 설정창(퀵 타일)을 누르세요. 화면 녹화 팝업 없이 스피커 수음(+자동 증폭)으로 즉시 시작됩니다.",
            12f,
            AndroidUiFactory.TextMuted));

        tab.AddView(controlsCard);
        return tab;
    }

    private LinearLayout BuildViewingProfileCard()
    {
        var card = AndroidUiFactory.CreateSectionCard(this);
        card.AddView(AndroidUiFactory.CreateHeaderRow(
            this,
            AndroidUiFactory.CreateSectionHeader(this, "시청 프로필 (원탭 즉시 최적화)"),
            AndroidUiFactory.CreatePillBadge(this, "비밀모드 최적화", Color.Rgb(30, 58, 138), Color.Rgb(191, 219, 254))));

        var chipLabels = ViewingProfileCatalog.Profiles.Select(static p => p.ShortChipLabel).ToArray();
        var (chipsRow, setProfileIdx) = AndroidUiFactory.CreateScrollableChipRow(
            this,
            null,
            chipLabels,
            ResolveActiveViewingProfileIndex(_host.RuntimePreferences, _host.StyleSettings),
            ApplyViewingProfileByIndex,
            () => _suppressUiEvents);
        _setViewingProfileSelection = setProfileIdx;
        card.AddView(chipsRow);

        _viewingProfileDescView = AndroidUiFactory.CreateTextView(
            this,
            "시청 환경에 맞는 프로필을 선택하면 오디오 소스·언어 힌트·자막 위치가 한 번에 맞춰집니다.",
            12f,
            AndroidUiFactory.TextSecondary);
        _viewingProfileDescView.SetPadding(0, AndroidUiFactory.DpToPx(this, 6), 0, AndroidUiFactory.DpToPx(this, 8));
        card.AddView(_viewingProfileDescView);

        _viewingProfileModelCta = AndroidUiFactory.CreateActionButton(this, "이 프로필의 추천 모델 조합 보기", Color.Rgb(14, 74, 110), compact: true);
        _viewingProfileModelCta.Click += (_, _) =>
        {
            AndroidUiFactory.PerformSemanticHaptic(_viewingProfileModelCta, SemanticHapticType.Confirm);
            SelectTab(TabModels, withHaptic: false);
        };
        card.AddView(_viewingProfileModelCta, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        return card;
    }

    private void ApplyViewingProfileByIndex(int index)
    {
        if (index < 0 || index >= ViewingProfileCatalog.Profiles.Count)
        {
            return;
        }

        var profile = ViewingProfileCatalog.Profiles[index];
        _host.UpdateRuntimePreferences(profile.ApplyToPreferences);
        _host.UpdateStyleSettings(profile.ApplyToStyle);
        SyncViewingProfileSummary(_host.RuntimePreferences, _host.StyleSettings);
        Toast.MakeText(this, $"'{profile.Title}' 프로필을 적용했습니다.", ToastLength.Short)?.Show();
    }

    private static int ResolveActiveViewingProfileIndex(
        SubtitleRuntimePreferences prefs,
        OverlayStyleSettings style)
    {
        var matchedId = ViewingProfileCatalog.MatchActiveProfileId(prefs, style);
        if (string.IsNullOrWhiteSpace(matchedId))
        {
            return -1;
        }

        for (var i = 0; i < ViewingProfileCatalog.Profiles.Count; i++)
        {
            if (string.Equals(ViewingProfileCatalog.Profiles[i].Id, matchedId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void SyncViewingProfileSummary(
        SubtitleRuntimePreferences prefs,
        OverlayStyleSettings style)
    {
        var idx = ResolveActiveViewingProfileIndex(prefs, style);
        _setViewingProfileSelection(idx);
        if (idx >= 0)
        {
            var profile = ViewingProfileCatalog.Profiles[idx];
            _viewingProfileDescView.Text = profile.Description;

            var isRecommendedActive = _manifest is not null &&
                ModelPresetCatalog.BuildPresets(_manifest.Models, _installedModels, _host.ActiveSelection)
                    .Any(p => string.Equals(p.Id, profile.RecommendedModelPresetId, StringComparison.OrdinalIgnoreCase) && p.IsFullyActive);
            _viewingProfileModelCta.Visibility = isRecommendedActive ? ViewStates.Gone : ViewStates.Visible;
        }
        else
        {
            _viewingProfileDescView.Text = "사용자 맞춤 설정이 적용 중입니다. 위 프로필 칩을 탭하면 비밀모드·일반 영상 설정으로 즉시 전환됩니다.";
            _viewingProfileModelCta.Visibility = ViewStates.Gone;
        }
    }

    private LinearLayout BuildStyleTab()
    {
        var tab = new LinearLayout(this) { Orientation = Orientation.Vertical };

        // Top Viewing Area: Direct-Manipulation WYSIWYG Live Subtitle Preview Stage
        tab.AddView(BuildLiveStylePreviewCard());

        // Theme, Safe-Zone & Bilingual Hierarchy Card
        var visualCard = AndroidUiFactory.CreateSectionCard(this);
        visualCard.AddView(AndroidUiFactory.CreateSectionHeader(this, "자막 가독성 · 위치 · 이중 언어 배치"));

        var (themeChips, setTheme) = AndroidUiFactory.CreateScrollableChipRow(
            this,
            "WCAG 2.2 시각 테마 프리셋",
            ThemePresetOptions,
            (int)_host.StyleSettings.ThemePreset,
            pos =>
            {
                var preset = (SubtitleThemePreset)pos;
                var recommendedAlpha = preset switch
                {
                    SubtitleThemePreset.SoftTranslucent => 60,
                    SubtitleThemePreset.CleanOutline => 0,
                    SubtitleThemePreset.HighContrastYellow => 95,
                    _ => 75
                };
                var updated = _host.UpdateStyleSettings(s => s with
                {
                    ThemePreset = preset,
                    BackgroundAlphaPercent = recommendedAlpha
                });
                SyncStyleControlValues(updated);
            },
            () => _suppressUiEvents);
        _setThemePresetSelection = setTheme;
        visualCard.AddView(themeChips);

        var (posChips, setPos) = AndroidUiFactory.CreateScrollableChipRow(
            this,
            "안전 영역(Safe-Zone) 위치 프리셋",
            PositionPresetOptions,
            Math.Min((int)_host.StyleSettings.PositionPreset, PositionPresetOptions.Length - 1),
            pos =>
            {
                var updated = _host.UpdateStyleSettings(s => s with
                {
                    PositionPreset = (OverlayPositionPreset)pos,
                    OffsetX = 0,
                    LandscapeOffsetX = 0,
                    LandscapeOffsetY = 0,
                    HasCustomLandscapePosition = false
                });
                SyncStyleControlValues(updated);
            },
            () => _suppressUiEvents);
        _setPositionPresetSelection = setPos;
        visualCard.AddView(posChips);

        var (orderGroup, setOrder) = AndroidUiFactory.CreateConnectedButtonGroup(
            this,
            "이중 자막 상·하 순서 (시선 연구 기반)",
            BilingualOrderOptions,
            (int)_host.StyleSettings.BilingualOrder,
            pos =>
            {
                var updated = _host.UpdateStyleSettings(s => s with { BilingualOrder = (BilingualLineOrder)pos });
                UpdateLiveStylePreview(updated);
            },
            () => _suppressUiEvents);
        _setBilingualOrderSelection = setOrder;
        visualCard.AddView(orderGroup);

        var (displayGroup, setDisplay) = AndroidUiFactory.CreateConnectedButtonGroup(
            this,
            "자막 표시 모드",
            DisplayModeOptions,
            (int)_host.StyleSettings.DisplayMode,
            pos =>
            {
                var updated = _host.UpdateStyleSettings(s => s with { DisplayMode = (SubtitleDisplayMode)pos });
                UpdateLiveStylePreview(updated);
            },
            () => _suppressUiEvents);
        _setDisplayModeSelection = setDisplay;
        visualCard.AddView(displayGroup);

        tab.AddView(visualCard);

        // Typography Sliders & Overlay Behavior Card
        var detailCard = AndroidUiFactory.CreateSectionCard(this);
        detailCard.AddView(AndroidUiFactory.CreateSectionHeader(this, "글자 크기 · 불투명도 · 인터랙션"));

        _fontSizeLabel = AndroidUiFactory.CreateTextView(this, "글자 크기: 20 sp", 13.5f, AndroidUiFactory.TextSecondary, tabularNums: true);
        _fontSizeLabel.SetPadding(0, AndroidUiFactory.DpToPx(this, 8), 0, 0);
        detailCard.AddView(_fontSizeLabel);

        _fontSizeSeekBar = new SeekBar(this)
        {
            Max = (int)(OverlayStyleSettings.MaxFontSizeSp - OverlayStyleSettings.MinFontSizeSp)
        };
        _fontSizeSeekBar.SetMinimumHeight(AndroidUiFactory.DpToPx(this, 48));
        AndroidUiFactory.StyleSeekBar(this, _fontSizeSeekBar);
        _fontSizeSeekBar.ProgressChanged += (_, e) =>
        {
            if (_suppressUiEvents || !e.FromUser)
            {
                return;
            }

            AndroidUiFactory.PerformSemanticHaptic(_fontSizeSeekBar, SemanticHapticType.SegmentTick);
            var updated = _host.UpdateStyleSettings(s => s with { FontSizeSp = OverlayStyleSettings.MinFontSizeSp + e.Progress });
            UpdateStyleLabelsAndPreview(updated);
        };
        detailCard.AddView(_fontSizeSeekBar);

        _alphaLabel = AndroidUiFactory.CreateTextView(this, "배경 불투명도: 72%", 13.5f, AndroidUiFactory.TextSecondary, tabularNums: true);
        _alphaLabel.SetPadding(0, AndroidUiFactory.DpToPx(this, 8), 0, 0);
        detailCard.AddView(_alphaLabel);

        _alphaSeekBar = new SeekBar(this) { Max = OverlayStyleSettings.MaxBackgroundAlphaPercent };
        _alphaSeekBar.SetMinimumHeight(AndroidUiFactory.DpToPx(this, 48));
        AndroidUiFactory.StyleSeekBar(this, _alphaSeekBar);
        _alphaSeekBar.ProgressChanged += (_, e) =>
        {
            if (_suppressUiEvents || !e.FromUser)
            {
                return;
            }

            AndroidUiFactory.PerformSemanticHaptic(_alphaSeekBar, SemanticHapticType.SegmentTick);
            var updated = _host.UpdateStyleSettings(s => s with { BackgroundAlphaPercent = e.Progress });
            UpdateStyleLabelsAndPreview(updated);
        };
        detailCard.AddView(_alphaSeekBar);

        _dragModeSwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "위치 드래그 이동 모드 (더블탭 시 Roll-up 전환)",
            isChecked => _host.SetDragEditMode(isChecked),
            () => _suppressUiEvents);
        detailCard.AddView(_dragModeSwitch);

        _rollUpSwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "Roll-up 누적 보기 (최근 최대 4줄 · 좌측 정렬)",
            isChecked =>
            {
                var updated = _host.UpdateStyleSettings(s => s with { IsRollUpMode = isChecked });
                UpdateLiveStylePreview(updated);
            },
            () => _suppressUiEvents);
        detailCard.AddView(_rollUpSwitch);

        _bubbleSwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "최소화 플로팅 버블 모드 ('자막' 알약 축소)",
            isChecked => _host.UpdateStyleSettings(s => s with { IsMinimizedBubble = isChecked }),
            () => _suppressUiEvents);
        detailCard.AddView(_bubbleSwitch);

        tab.AddView(detailCard);
        return tab;
    }

    private LinearLayout BuildModelsTab()
    {
        var tab = new LinearLayout(this) { Orientation = Orientation.Vertical };

        // Storage Summary Card (Samsung Galaxy AI Language Packs style)
        var storageCard = AndroidUiFactory.CreateSectionCard(this, topMarginDp: 0);
        var headerCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        headerCol.AddView(AndroidUiFactory.CreateSectionHeader(this, "온디바이스 AI 모델 관리"));
        _storageStatusText = AndroidUiFactory.CreateTextView(this, "저장 공간 계산 중...", 12.5f, AndroidUiFactory.TextMuted, tabularNums: true);
        _storageStatusText.SetPadding(0, AndroidUiFactory.DpToPx(this, 4), 0, 0);
        headerCol.AddView(_storageStatusText);

        _refreshCatalogButton = AndroidUiFactory.CreateActionButton(this, "새로고침", AndroidUiFactory.NeutralBg, compact: true);
        _refreshCatalogButton.Click += (_, _) => _ = RefreshCatalogFromRemoteAsync();
        storageCard.AddView(AndroidUiFactory.CreateHeaderRow(this, headerCol, _refreshCatalogButton));

        _storageUsageBar = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max = 100,
            Progress = 0
        };
        AndroidUiFactory.StyleProgressBar(this, _storageUsageBar);
        storageCard.AddView(_storageUsageBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 8)
        });
        tab.AddView(storageCard);

        // Knox Secure Folder & Local Model Transfer Card (High visibility right under storage summary)
        tab.AddView(BuildKnoxSecureFolderTransferCard());

        // Tier 1: Plain-Language Scenario Recommendation Bundles (Kocielnik CHI '19 / Amershi CHI '19 G2/G11)
        var presetsCard = AndroidUiFactory.CreateSectionCard(this);
        presetsCard.AddView(AndroidUiFactory.CreateSectionHeader(this, "시나리오별 추천 조합 (원터치 설치)"));
        presetsCard.AddView(AndroidUiFactory.CreateTextView(
            this,
            "복잡한 모델 선택 없이 시청 목적에 맞는 3종(VAD·STT·번역) 조합을 한 번에 설치하고 즉시 적용합니다.",
            12f,
            AndroidUiFactory.TextMuted));
        _presetBundlesContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _presetBundlesContainer.SetPadding(0, AndroidUiFactory.DpToPx(this, 10), 0, 0);
        presetsCard.AddView(_presetBundlesContainer);
        tab.AddView(presetsCard);

        // Tier 2: Category Filter Chips + 20-Model Catalog
        var catalogCard = AndroidUiFactory.CreateSectionCard(this);
        catalogCard.AddView(AndroidUiFactory.CreateSectionHeader(this, "전체 모델 카탈로그 (20종 · 직접 선택 · SAF 임포트)"));

        var (filterChips, _) = AndroidUiFactory.CreateScrollableChipRow(
            this,
            null,
            ModelCategoryFilterOptions,
            0,
            pos =>
            {
                _selectedModelCategoryFilter = pos switch
                {
                    1 => ModelCategory.Vad,
                    2 => ModelCategory.Stt,
                    3 => ModelCategory.Mt,
                    _ => null
                };
                RenderModelCards();
            },
            () => _suppressUiEvents);
        catalogCard.AddView(filterChips);

        _modelsContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _modelsContainer.SetPadding(0, AndroidUiFactory.DpToPx(this, 8), 0, 0);
        catalogCard.AddView(_modelsContainer);
        tab.AddView(catalogCard);

        return tab;
    }

    private LinearLayout BuildAdvancedTab()
    {
        var tab = new LinearLayout(this) { Orientation = Orientation.Vertical };

        // Transcript History Card
        var historyCard = AndroidUiFactory.CreateSectionCard(this, topMarginDp: 0);
        _historyCountBadge = AndroidUiFactory.CreatePillBadge(this, "0 문장", Color.Rgb(51, 65, 85), Color.Rgb(226, 232, 240));
        historyCard.AddView(AndroidUiFactory.CreateHeaderRow(
            this,
            AndroidUiFactory.CreateSectionHeader(this, "실시간 대본 히스토리"),
            _historyCountBadge));

        historyCard.AddView(AndroidUiFactory.CreateTextView(
            this,
            "항목을 탭하면 클립보드에 복사됩니다. (.SRT 자막 파일 또는 이중 언어 .TXT 내보내기)",
            12f,
            AndroidUiFactory.TextMuted));

        var exportSrtBtn = AndroidUiFactory.CreateActionButton(this, ".SRT 내보내기", AndroidUiFactory.AccentBlue);
        exportSrtBtn.Click += (_, _) => LaunchTranscriptExportPicker(isSrt: true);

        var exportTxtBtn = AndroidUiFactory.CreateActionButton(this, ".TXT 내보내기", Color.Rgb(30, 64, 175));
        exportTxtBtn.Click += (_, _) => LaunchTranscriptExportPicker(isSrt: false);
        historyCard.AddView(AndroidUiFactory.CreateTwoColumnRow(this, exportSrtBtn, exportTxtBtn, topMarginDp: 10));

        var clearBtn = AndroidUiFactory.CreateActionButton(this, "히스토리 비우기", Color.Rgb(71, 85, 105));
        clearBtn.Click += (_, _) => ConfirmClearHistory();
        historyCard.AddView(clearBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 8)
        });

        _historyListContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _historyListContainer.SetPadding(0, AndroidUiFactory.DpToPx(this, 10), 0, 0);
        historyCard.AddView(_historyListContainer);
        tab.AddView(historyCard);

        // Custom Glossary Card
        var glossaryCard = AndroidUiFactory.CreateSectionCard(this);
        glossaryCard.AddView(AndroidUiFactory.CreateSectionHeader(this, "사용자 정의 용어집 (고유명사 고정 번역)"));
        glossaryCard.AddView(AndroidUiFactory.CreateTextView(
            this,
            "한 줄에 하나씩 '원문=고정번역어' 형식으로 입력합니다.",
            12f,
            AndroidUiFactory.TextMuted));

        _glossaryEditText = new EditText(this)
        {
            Hint = "예:\nOpenAI=오픈AI\nKubernetes=쿠버네티스",
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine,
            Gravity = GravityFlags.Top | GravityFlags.Start,
            Background = AndroidUiFactory.CreateFocusedInputBackground(this)
        };
        _glossaryEditText.SetMinLines(3);
        _glossaryEditText.SetMaxLines(6);
        _glossaryEditText.SetTextSize(ComplexUnitType.Sp, 13.5f);
        _glossaryEditText.SetTextColor(Color.White);
        _glossaryEditText.SetHintTextColor(AndroidUiFactory.TextMuted);
        var editPad = AndroidUiFactory.DpToPx(this, 12);
        _glossaryEditText.SetPadding(editPad, editPad, editPad, editPad);
        glossaryCard.AddView(_glossaryEditText, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 8)
        });

        var saveGlossaryBtn = AndroidUiFactory.CreateActionButton(this, "용어집 저장 및 즉시 적용", AndroidUiFactory.SuccessSolid);
        saveGlossaryBtn.Click += (_, _) =>
        {
            AndroidUiFactory.PerformSemanticHaptic(saveGlossaryBtn, SemanticHapticType.Confirm);
            var raw = _glossaryEditText.Text ?? string.Empty;
            var parsed = SubtitleGlossary.Parse(raw);
            _host.UpdateRuntimePreferences(p => p with { GlossaryText = raw });
            Toast.MakeText(this, $"용어집 {parsed.Entries.Count}개 항목을 저장했습니다.", ToastLength.Short)?.Show();
        };
        glossaryCard.AddView(saveGlossaryBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 8)
        });
        tab.AddView(glossaryCard);

        // Post-Processing Filter Card
        var filterCard = AndroidUiFactory.CreateSectionCard(this);
        filterCard.AddView(AndroidUiFactory.CreateSectionHeader(this, "자막 후처리 필터"));

        _soundEventSwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "사운드 이벤트 라벨 표시 ([음악]/[웃음]/[박수])",
            isChecked => _host.UpdateRuntimePreferences(p => p with { ShowSoundEventLabels = isChecked }),
            () => _suppressUiEvents);
        filterCard.AddView(_soundEventSwitch);

        _profanitySwitch = AndroidUiFactory.CreateToggleSwitch(
            this, "비속어 마스킹 필터 (중간 글자 * 처리)",
            isChecked => _host.UpdateRuntimePreferences(p => p with { MaskProfanity = isChecked }),
            () => _suppressUiEvents);
        filterCard.AddView(_profanitySwitch);
        tab.AddView(filterCard);

        return tab;
    }

    private FrameLayout BuildBrandedHeroHeader()
    {
        var radiusPx = AndroidUiFactory.DpToPx(this, 24);
        var heroCard = new FrameLayout(this)
        {
            Background = AndroidUiFactory.CreateRoundedBackground(Color.Rgb(14, 18, 24), radiusPx),
            ClipToOutline = true
        };
        heroCard.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            AndroidUiFactory.DpToPx(this, 132));

        var bannerImage = new ImageView(this);
        bannerImage.SetImageResource(Resource.Drawable.app_hero_banner);
        bannerImage.SetScaleType(ImageView.ScaleType.CenterCrop);
        heroCard.AddView(bannerImage, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent));

        var scrim = new View(this)
        {
            Background = new GradientDrawable(
                GradientDrawable.Orientation.TopBottom,
                [
                    Color.Argb(64, 10, 14, 22).ToArgb(),
                    Color.Argb(236, 10, 14, 22).ToArgb()
                ])
        };
        heroCard.AddView(scrim, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent));

        var borderOverlay = new View(this)
        {
            Background = AndroidUiFactory.CreateRoundedBackground(
                Color.Transparent,
                radiusPx,
                AndroidUiFactory.CardStroke,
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
        titleCol.AddView(AndroidUiFactory.CreateTextView(this, "Galaxy Live Subtitle", 19.5f, Color.White, bold: true));
        titleCol.AddView(AndroidUiFactory.CreateTextView(this, "100% 온디바이스 실시간 번역 자막 · v1.5.1", 12f, AndroidUiFactory.TextSecondary));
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

    private FrameLayout BuildLiveStylePreviewCard()
    {
        var radiusPx = AndroidUiFactory.DpToPx(this, 24);
        var stage = new FrameLayout(this)
        {
            Background = new GradientDrawable(
                GradientDrawable.Orientation.TlBr,
                [
                    Color.Rgb(24, 38, 66).ToArgb(),
                    Color.Rgb(15, 23, 42).ToArgb(),
                    Color.Rgb(30, 41, 59).ToArgb()
                ]),
            ClipToOutline = true
        };
        if (stage.Background is GradientDrawable gd)
        {
            gd.SetCornerRadius(radiusPx);
            gd.SetStroke(AndroidUiFactory.DpToPx(this, 1), AndroidUiFactory.CardStroke);
        }

        stage.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            AndroidUiFactory.DpToPx(this, 184));

        _previewZoneBadge = AndroidUiFactory.CreatePillBadge(
            this,
            "실시간 미리보기 · 숏폼 안전",
            Color.Argb(180, 15, 23, 42),
            AndroidUiFactory.AccentCyan);
        var badgeLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent,
            ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Top | GravityFlags.Start)
        {
            LeftMargin = AndroidUiFactory.DpToPx(this, 12),
            TopMargin = AndroidUiFactory.DpToPx(this, 12)
        };
        stage.AddView(_previewZoneBadge, badgeLp);

        _previewSubtitleBox = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _previewSubtitleBox.SetGravity(GravityFlags.CenterHorizontal);
        var boxPadH = AndroidUiFactory.DpToPx(this, 14);
        var boxPadV = AndroidUiFactory.DpToPx(this, 8);
        _previewSubtitleBox.SetPadding(boxPadH, boxPadV, boxPadH, boxPadV);

        _previewPrimaryLine = new OutlinedSubtitleTextView(this)
        {
            Text = "오늘 서울 날씨가 정말 맑고 화창해요.",
            Gravity = GravityFlags.Center
        };
        _previewPrimaryLine.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        _previewPrimaryLine.SetLineSpacing(0f, 1.32f);

        _previewSecondaryLine = new OutlinedSubtitleTextView(this)
        {
            Text = "The weather in Seoul is super clear and sunny today.",
            Gravity = GravityFlags.Center
        };
        _previewSecondaryLine.SetLineSpacing(0f, 1.30f);

        _previewSubtitleBox.AddView(_previewPrimaryLine);
        _previewSubtitleBox.AddView(_previewSecondaryLine);

        var boxLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent,
            ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Bottom | GravityFlags.CenterHorizontal)
        {
            LeftMargin = AndroidUiFactory.DpToPx(this, 16),
            RightMargin = AndroidUiFactory.DpToPx(this, 16),
            BottomMargin = AndroidUiFactory.DpToPx(this, 18)
        };
        stage.AddView(_previewSubtitleBox, boxLp);

        return stage;
    }

    private LinearLayout BuildStickyPrimaryCtaDock()
    {
        var dock = new LinearLayout(this) { Orientation = Orientation.Vertical };
        dock.SetBackgroundColor(AndroidUiFactory.DockSurface);

        var divider = new View(this);
        divider.SetBackgroundColor(AndroidUiFactory.BorderHairline);
        dock.AddView(divider, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, AndroidUiFactory.DpToPx(this, 1))));

        var inner = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var padH = AndroidUiFactory.DpToPx(this, 16);
        var padV = AndroidUiFactory.DpToPx(this, 8);
        inner.SetPadding(padH, padV, padH, AndroidUiFactory.DpToPx(this, 6));

        _ctaSupportingHint = AndroidUiFactory.CreateTextView(
            this,
            "준비 상태를 확인하는 중...",
            12f,
            AndroidUiFactory.TextSecondary,
            lineSpacingMultiplier: 1.3f);
        _ctaSupportingHint.SetPadding(0, 0, 0, AndroidUiFactory.DpToPx(this, 6));
        inner.AddView(_ctaSupportingHint);

        _primaryCtaButton = AndroidUiFactory.CreateActionButton(this, "지금 자막 켜기", AndroidUiFactory.AccentBlue);
        _primaryCtaButton.SetMinimumHeight(AndroidUiFactory.DpToPx(this, 52));
        _primaryCtaButton.SetTextSize(ComplexUnitType.Sp, 15f);
        _primaryCtaButton.Click += (_, _) => OnPrimaryCtaClicked();
        inner.AddView(_primaryCtaButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        dock.AddView(inner);
        return dock;
    }

    private LinearLayout BuildBottomNavigationBar()
    {
        var navWrapper = new LinearLayout(this) { Orientation = Orientation.Vertical };
        navWrapper.SetBackgroundColor(AndroidUiFactory.ChromeBar);

        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetPadding(AndroidUiFactory.DpToPx(this, 8), AndroidUiFactory.DpToPx(this, 4), AndroidUiFactory.DpToPx(this, 8), AndroidUiFactory.DpToPx(this, 4));

        for (var i = 0; i < TabLabels.Length; i++)
        {
            var capturedTab = i;
            var itemCol = new LinearLayout(this)
            {
                Orientation = Orientation.Vertical,
                Clickable = true,
                Background = AndroidUiFactory.CreateRippleRoundedBackground(Color.Transparent, AndroidUiFactory.DpToPx(this, 16))
            };
            itemCol.SetGravity(GravityFlags.Center);
            itemCol.SetMinimumHeight(AndroidUiFactory.DpToPx(this, 54));
            AndroidUiFactory.AttachPressScaleFeedback(itemCol, 0.96f);

            var pill = new FrameLayout(this)
            {
                Background = AndroidUiFactory.CreateRoundedBackground(Color.Transparent, AndroidUiFactory.DpToPx(this, 999))
            };
            var iconView = new ImageView(this);
            iconView.SetImageResource(TabIconResources[i]);
            iconView.SetScaleType(ImageView.ScaleType.CenterInside);
            var iconSize = AndroidUiFactory.DpToPx(this, 20);
            var iconLp = new FrameLayout.LayoutParams(iconSize, iconSize)
            {
                Gravity = GravityFlags.Center
            };
            pill.AddView(iconView, iconLp);

            var pillLp = new LinearLayout.LayoutParams(AndroidUiFactory.DpToPx(this, 56), AndroidUiFactory.DpToPx(this, 30))
            {
                BottomMargin = AndroidUiFactory.DpToPx(this, 3)
            };
            itemCol.AddView(pill, pillLp);

            var label = AndroidUiFactory.CreateTextView(this, TabLabels[i], 11.5f, AndroidUiFactory.TextMuted, bold: true);
            label.Gravity = GravityFlags.Center;
            itemCol.AddView(label);

            itemCol.Click += (_, _) => SelectTab(capturedTab, withHaptic: true);

            _tabPills[i] = pill;
            _tabIcons[i] = iconView;
            _tabButtons[i] = label;

            bar.AddView(itemCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }

        navWrapper.AddView(bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return navWrapper;
    }

    private void SelectTab(int tabIndex, bool withHaptic)
    {
        var previousTab = _activeTabIndex;
        _activeTabIndex = Math.Clamp(tabIndex, 0, _tabPanels.Length - 1);
        var reducedMotion = AndroidUiFactory.IsReducedMotionEnabled(this);

        for (var i = 0; i < _tabPanels.Length; i++)
        {
            var selected = i == _activeTabIndex;
            _tabPanels[i].Animate()?.Cancel();
            _tabPanels[i].Visibility = selected ? ViewStates.Visible : ViewStates.Gone;

            _tabPills[i].Background = AndroidUiFactory.CreateRoundedBackground(
                selected ? AndroidUiFactory.AccentSelectedBg : Color.Transparent,
                AndroidUiFactory.DpToPx(this, 999));
            _tabIcons[i].SetColorFilter(selected ? AndroidUiFactory.AccentCyan : AndroidUiFactory.TextMuted, PorterDuff.Mode.SrcIn);
            _tabButtons[i].SetTextColor(selected ? AndroidUiFactory.TextPrimary : AndroidUiFactory.TextMuted);
        }

        if (withHaptic && previousTab != _activeTabIndex && !reducedMotion)
        {
            var activePanel = _tabPanels[_activeTabIndex];
            activePanel.Alpha = 0f;
            activePanel.TranslationY = AndroidUiFactory.DpToPx(this, 6);
            activePanel.Animate()?
                .Alpha(1f)?
                .TranslationY(0f)?
                .SetDuration(AndroidUiFactory.DurationTabMs)?
                .SetInterpolator(AndroidUiFactory.CreateEaseOutInterpolator())?
                .Start();
        }
        else
        {
            _tabPanels[_activeTabIndex].Alpha = 1f;
            _tabPanels[_activeTabIndex].TranslationY = 0f;
        }

        if (withHaptic)
        {
            AndroidUiFactory.PerformSemanticHaptic(_tabButtons[_activeTabIndex], SemanticHapticType.SegmentTick);
        }

        _contentScrollView.Post(() => _contentScrollView.ScrollTo(0, 0));
    }

    private LinearLayout BuildDrmWarningBanner()
    {
        var banner = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            Visibility = ViewStates.Gone,
            Background = AndroidUiFactory.CreateRoundedBackground(
                AndroidUiFactory.WarnBg,
                AndroidUiFactory.DpToPx(this, 20),
                AndroidUiFactory.WarnBorder,
                Math.Max(1, AndroidUiFactory.DpToPx(this, 1)))
        };
        var pad = AndroidUiFactory.DpToPx(this, 16);
        banner.SetPadding(pad, pad, pad, pad);
        banner.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 12)
        };

        var warnText = AndroidUiFactory.CreateTextView(
            this,
            "비밀모드·보안 영상의 내부 소리 차단이 감지됐어요. 스피커로 재생하면서 '마이크 통역'으로 바꾸면 바로 자막이 이어집니다.",
            12.5f,
            AndroidUiFactory.WarnFg,
            lineSpacingMultiplier: 1.38f);
        AndroidUiFactory.ApplyLeadingIcon(this, warnText, Resource.Drawable.ic_lucide_alert_circle, 16, AndroidUiFactory.WarnBorder, paddingDp: 8);
        banner.AddView(warnText);

        var switchMicBtn = AndroidUiFactory.CreateActionButton(this, "마이크 통역 모드로 전환", AndroidUiFactory.WarnSolid);
        switchMicBtn.Click += (_, _) =>
        {
            AndroidUiFactory.PerformSemanticHaptic(switchMicBtn, SemanticHapticType.Confirm);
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

    private void BindInitialControls()
    {
        var style = _host.StyleSettings;
        var runtime = _host.RuntimePreferences;
        _suppressUiEvents = true;
        try
        {
            _setAudioSourceSelection((int)runtime.AudioSource);
            _setLanguageHintSelection((int)runtime.LanguageHint);
            _setPresetSelection((int)runtime.Preset);
            _autoFallbackSwitch.Checked = runtime.AutoFallbackToMicrophone;
            _micBoostSwitch.Checked = runtime.MicrophoneSpeakerBoost;

            SyncStyleControlValues(style);
            SyncViewingProfileSummary(runtime, style);

            _soundEventSwitch.Checked = runtime.ShowSoundEventLabels;
            _profanitySwitch.Checked = runtime.MaskProfanity;
            _glossaryEditText.Text = runtime.GlossaryText;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SyncStyleControlValues(OverlayStyleSettings style)
    {
        var prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            _setThemePresetSelection((int)style.ThemePreset);
            _setPositionPresetSelection(
                (int)style.PositionPreset < PositionPresetOptions.Length
                    ? (int)style.PositionPreset
                    : -1);

            _setBilingualOrderSelection((int)style.BilingualOrder);
            _setDisplayModeSelection((int)style.DisplayMode);
            _dragModeSwitch.Checked = style.IsDragEditMode;
            _rollUpSwitch.Checked = style.IsRollUpMode;
            _bubbleSwitch.Checked = style.IsMinimizedBubble;
            _fontSizeSeekBar.Progress = (int)Math.Round(style.FontSizeSp - OverlayStyleSettings.MinFontSizeSp);
            _alphaSeekBar.Progress = style.BackgroundAlphaPercent;
            UpdateStyleLabelsAndPreview(style);
            SyncViewingProfileSummary(_host.RuntimePreferences, style);
        }
        finally
        {
            _suppressUiEvents = prevSuppress;
        }
    }

    private void UpdateStyleLabelsAndPreview(OverlayStyleSettings style)
    {
        _fontSizeLabel.Text = $"글자 크기: {style.FontSizeSp:0} sp (보조 원문 {style.PreviewFontSizeSp:0.0} sp)";
        _alphaLabel.Text = $"배경 불투명도: {style.BackgroundAlphaPercent}%";
        UpdateLiveStylePreview(style);
    }

    private void UpdateLiveStylePreview(OverlayStyleSettings style)
    {
        var theme = SubtitleThemePalette.Resolve(style.ThemePreset, style.BackgroundAlphaPercent);
        var outlinePx = theme.UsesOutline ? AndroidUiFactory.DpToPx(this, theme.OutlineWidthDp) : 0f;
        var outlineColor = AndroidUiFactory.FromArgbUInt(theme.OutlineStrokeArgb);

        _previewSubtitleBox.Background = AndroidUiFactory.CreateRoundedBackground(
            AndroidUiFactory.FromArgbUInt(theme.BackgroundArgb),
            AndroidUiFactory.DpToPx(this, 12));

        var zoneLabel = style.PositionPreset switch
        {
            OverlayPositionPreset.ShortFormSafe => "숏폼 안전 (하단 24% · 우측 레일 회피)",
            OverlayPositionPreset.StandardBottom => "일반 영상 하단 (9%)",
            OverlayPositionPreset.TopSafe => "상단 안전 영역 (12%)",
            _ => style.HasCustomLandscapePosition
                ? $"사용자 드래그 (세로 X:{style.OffsetX}, Y:{style.OffsetY} · 가로 X:{style.LandscapeOffsetX}, Y:{style.LandscapeOffsetY})"
                : $"사용자 드래그 위치 (X:{style.OffsetX}, Y:{style.OffsetY})"
        };
        _previewZoneBadge.Text = $"실시간 미리보기 · {zoneLabel}";

        // Reorder lines per Romero-Ortells (2026) KoreanTop vs OriginalTop
        _previewSubtitleBox.RemoveAllViews();
        if (style.BilingualOrder == BilingualLineOrder.KoreanTop)
        {
            _previewSubtitleBox.AddView(_previewPrimaryLine);
            _previewSubtitleBox.AddView(_previewSecondaryLine);
        }
        else
        {
            _previewSubtitleBox.AddView(_previewSecondaryLine);
            _previewSubtitleBox.AddView(_previewPrimaryLine);
        }

        var showPrimary = style.DisplayMode != SubtitleDisplayMode.OriginalOnly;
        var showSecondary = style.DisplayMode != SubtitleDisplayMode.TranslatedOnly;
        var align = style.IsRollUpMode ? (GravityFlags.Start | GravityFlags.CenterVertical) : GravityFlags.Center;

        var isJapanesePreview = _host.RuntimePreferences.LanguageHint == SpokenLanguageHint.Ja;
        _previewPrimaryLine.Visibility = showPrimary ? ViewStates.Visible : ViewStates.Gone;
        _previewPrimaryLine.Gravity = align;
        _previewPrimaryLine.SetTextSize(ComplexUnitType.Sp, Math.Min(style.FontSizeSp, 24f));
        _previewPrimaryLine.SetTextColor(AndroidUiFactory.FromArgbUInt(theme.PrimaryTextArgb));
        _previewPrimaryLine.ConfigureOutline(outlinePx, outlineColor);
        _previewPrimaryLine.Text = isJapanesePreview
            ? (style.IsRollUpMode
                ? "오늘 밤은 바람이 시원해서 산책하기 딱 좋네.\n비밀모드 일본어 영상도 끊김 없이 번역돼요."
                : "오늘 밤은 바람이 시원해서 산책하기 딱 좋네.")
            : (style.IsRollUpMode
                ? "오늘 서울 날씨가 정말 맑고 화창해요.\n릴스 배경음악이 커도 선명하게 보여요."
                : "오늘 서울 날씨가 정말 맑고 화창해요.");

        _previewSecondaryLine.Visibility = showSecondary ? ViewStates.Visible : ViewStates.Gone;
        _previewSecondaryLine.Gravity = align;
        _previewSecondaryLine.SetTextSize(ComplexUnitType.Sp, Math.Min(style.PreviewFontSizeSp, 16f));
        _previewSecondaryLine.SetTextColor(AndroidUiFactory.FromArgbUInt(theme.SecondaryTextArgb));
        _previewSecondaryLine.ConfigureOutline(outlinePx * 0.85f, outlineColor);
        _previewSecondaryLine.Text = isJapanesePreview
            ? "今夜は風が涼しくて散歩にちょうどいいね。"
            : "The weather in Seoul is super clear and sunny today.";
    }

    private void RefreshReadinessAndRuntimeViews()
    {
        var hasOverlay = Settings.CanDrawOverlays(this);
        var hasAudio = CheckSelfPermission(Manifest.Permission.RecordAudio) == Permission.Granted;
        var hasNotifications = !OperatingSystem.IsAndroidVersionAtLeast(33) ||
                               CheckSelfPermission(Manifest.Permission.PostNotifications) == Permission.Granted;
        var hasVad = _installedModels.Any(static m => m.Category.SupportsVad());
        var hasStt = _installedModels.Any(static m => m.Category.SupportsStt());
        var hasMt = _installedModels.Any(static m => m.Category.SupportsTranslation());

        var activeProfileId = ViewingProfileCatalog.MatchActiveProfileId(_host.RuntimePreferences, _host.StyleSettings);
        var activeProfile = ViewingProfileCatalog.GetById(activeProfileId);
        var recommendedBundleLabel = activeProfile is not null && _manifest is not null
            ? ModelPresetCatalog.BuildPresets(_manifest.Models, _installedModels, _host.ActiveSelection)
                .FirstOrDefault(p => string.Equals(p.Id, activeProfile.RecommendedModelPresetId, StringComparison.OrdinalIgnoreCase))
                ?.BadgeText + " 팩"
            : null;

        var readiness = OnboardingReadinessPresenter.Evaluate(
            hasOverlayPermission: hasOverlay,
            hasAudioPermission: hasAudio,
            hasNotificationPermission: hasNotifications,
            hasVadModel: hasVad,
            hasSttModel: hasStt,
            hasMtModel: hasMt,
            isPipelineRunning: _host.IsRunning,
            audioSource: _host.RuntimePreferences.AudioSource,
            isDownloadingRecommended: _isBatchPresetInstalling || _activeDownloads.HasActiveDownloads,
            activeProfileName: activeProfile?.Title,
            recommendedBundleLabel: recommendedBundleLabel);

        // Hero status pill
        var isRunning = _host.IsRunning;
        var modeLabel = _host.RuntimePreferences.AudioSource == AudioSourceMode.Microphone ? "마이크 통역" : "내부 동영상";
        _runtimeStatusBadge.Text = isRunning ? $"실행 중 ({modeLabel})" : "대기 중";
        AndroidUiFactory.SetPillColor(
            this,
            _runtimeStatusBadge,
            isRunning ? AndroidUiFactory.SuccessBg : AndroidUiFactory.NeutralBg,
            isRunning ? AndroidUiFactory.SuccessFg : AndroidUiFactory.NeutralFg);

        // Sticky Bottom Primary CTA Dock (Never a dead disabled button — NN/g)
        _currentPrimaryCtaAction = readiness.PrimaryCta.Action;
        _ctaSupportingHint.Text = readiness.PrimaryCta.SupportingHint;
        _primaryCtaButton.Text = readiness.PrimaryCta.Label;
        AndroidUiFactory.ApplyButtonEnabledState(_primaryCtaButton, !readiness.PrimaryCta.IsBusy);
        var ctaColor = readiness.PrimaryCta.IsDestructive
            ? AndroidUiFactory.DangerRed
            : readiness.PrimaryCta.IsBusy
                ? AndroidUiFactory.WarnSolid
                : readiness.IsReadyToStart
                    ? AndroidUiFactory.SuccessSolid
                    : AndroidUiFactory.AccentBlue;
        AndroidUiFactory.SetButtonColor(this, _primaryCtaButton, ctaColor);

        RenderReadinessChecklist(readiness);
    }

    private void RenderReadinessChecklist(OnboardingReadinessState readiness)
    {
        _readinessChecklistContainer.RemoveAllViews();

        if (readiness.IsReadyToStart && readiness.CompletedCount == readiness.TotalCount)
        {
            var readyRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            readyRow.SetGravity(GravityFlags.CenterVertical);
            readyRow.AddView(AndroidUiFactory.CreatePillBadge(this, "✓ 준비 완료", AndroidUiFactory.SuccessBg, AndroidUiFactory.SuccessFg));
            var msg = AndroidUiFactory.CreateTextView(
                this,
                "필수 권한과 오프라인 자막 AI 팩이 모두 준비됐어요.",
                13f,
                AndroidUiFactory.TextSecondary,
                lineSpacingMultiplier: 1.35f);
            msg.SetPadding(AndroidUiFactory.DpToPx(this, 10), 0, 0, 0);
            readyRow.AddView(msg, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            _readinessChecklistContainer.AddView(readyRow);
            return;
        }

        var progressLabel = readiness.IsReadyToStart
            ? $"필수 {readiness.RequiredCompletedCount}/{readiness.RequiredTotalCount} 완료 · 바로 시작 가능"
            : $"필수 {readiness.RequiredCompletedCount} / {readiness.RequiredTotalCount} 완료";
        var progressBadge = AndroidUiFactory.CreatePillBadge(
            this,
            progressLabel,
            readiness.IsReadyToStart ? AndroidUiFactory.SuccessBg : AndroidUiFactory.InfoBg,
            readiness.IsReadyToStart ? AndroidUiFactory.SuccessFg : AndroidUiFactory.InfoFg);
        progressBadge.FontFeatureSettings = "tnum";
        _readinessChecklistContainer.AddView(AndroidUiFactory.CreateHeaderRow(
            this,
            AndroidUiFactory.CreateSectionHeader(this, "시작 전 준비 체크리스트"),
            progressBadge));

        foreach (var item in readiness.ChecklistItems)
        {
            var row = new LinearLayout(this)
            {
                Orientation = Orientation.Horizontal,
                Background = AndroidUiFactory.CreateRoundedBackground(
                    AndroidUiFactory.SubSurface,
                    AndroidUiFactory.DpToPx(this, 12),
                    AndroidUiFactory.BorderHairline,
                    Math.Max(1, AndroidUiFactory.DpToPx(this, 1)))
            };
            row.SetGravity(GravityFlags.CenterVertical);
            var pad = AndroidUiFactory.DpToPx(this, 12);
            row.SetPadding(pad, pad, pad, pad);
            row.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = AndroidUiFactory.DpToPx(this, 8)
            };

            var iconView = new ImageView(this);
            iconView.SetImageResource(item.IsCompleted
                ? Resource.Drawable.ic_lucide_check_circle
                : Resource.Drawable.ic_lucide_alert_circle);
            iconView.SetColorFilter(
                item.IsCompleted
                    ? AndroidUiFactory.SuccessFg
                    : item.IsRequired
                        ? AndroidUiFactory.WarnBorder
                        : AndroidUiFactory.TextMuted,
                PorterDuff.Mode.SrcIn);
            var iconSize = AndroidUiFactory.DpToPx(this, 20);
            row.AddView(iconView, new LinearLayout.LayoutParams(iconSize, iconSize)
            {
                RightMargin = AndroidUiFactory.DpToPx(this, 10)
            });

            var textCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
            textCol.AddView(AndroidUiFactory.CreateTextView(this, item.Title, 13.5f, AndroidUiFactory.TextPrimary, bold: true));
            textCol.AddView(AndroidUiFactory.CreateTextView(this, item.StatusText, 12f, AndroidUiFactory.TextMuted, lineSpacingMultiplier: 1.35f));
            row.AddView(textCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

            if (!item.IsCompleted)
            {
                var fixAction = item.FixAction;
                var fixBtn = AndroidUiFactory.CreateActionButton(
                    this,
                    item.FixButtonLabel,
                    item.IsRequired ? AndroidUiFactory.AccentBlue : AndroidUiFactory.NeutralBg,
                    compact: true);
                fixBtn.Click += (_, _) => ExecuteReadinessAction(fixAction);
                row.AddView(fixBtn, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent,
                    ViewGroup.LayoutParams.WrapContent)
                {
                    LeftMargin = AndroidUiFactory.DpToPx(this, 8)
                });
            }

            _readinessChecklistContainer.AddView(row);
        }
    }

    private void OnPrimaryCtaClicked()
    {
        AndroidUiFactory.PerformSemanticHaptic(_primaryCtaButton, SemanticHapticType.Confirm);
        ExecuteReadinessAction(_currentPrimaryCtaAction);
    }

    private void ExecuteReadinessAction(PrimaryCtaAction action)
    {
        switch (action)
        {
            case PrimaryCtaAction.GrantOverlayPermission:
                StartActivity(AndroidUiFactory.CreateOverlayPermissionIntent(this));
                break;

            case PrimaryCtaAction.GrantRuntimePermissions:
                RequestAudioAndNotificationPermissions();
                break;

            case PrimaryCtaAction.InstallRecommendedBundle:
                SelectTab(TabModels, withHaptic: false);
                var presets = _manifest is not null
                    ? ModelPresetCatalog.BuildPresets(_manifest.Models, _installedModels, _host.ActiveSelection)
                    : [];
                var recommended = presets.FirstOrDefault(p => p.Id == ModelPresetCatalog.KoreanReelsBestId) ?? presets.FirstOrDefault();
                if (recommended is not null)
                {
                    _ = InstallAndActivatePresetAsync(recommended);
                }
                break;

            case PrimaryCtaAction.StopSubtitles:
                StartService(AudioCaptureForegroundService.CreateStopIntent(this));
                break;

            case PrimaryCtaAction.StartSubtitles:
                StartSubtitleSession();
                break;
        }
    }

    private void StartSubtitleSession()
    {
        if (!Settings.CanDrawOverlays(this))
        {
            StartActivity(AndroidUiFactory.CreateOverlayPermissionIntent(this));
            return;
        }

        if (!_host.HasRequiredModelsInstalled)
        {
            SelectTab(TabModels, withHaptic: false);
            Toast.MakeText(this, "먼저 추천 3종 모델을 설치해 주세요.", ToastLength.Long)?.Show();
            return;
        }

        if (_host.RuntimePreferences.AudioSource == AudioSourceMode.Microphone)
        {
            if (CheckSelfPermission(Manifest.Permission.RecordAudio) != Permission.Granted)
            {
                RequestAudioAndNotificationPermissions();
                return;
            }

            StartForegroundService(AudioCaptureForegroundService.CreateStartMicrophoneIntent(this));
            return;
        }

        StartActivity(new Intent(this, typeof(MediaProjectionTrampolineActivity)));
    }

    private void RefreshDrmBanner(bool isDrmSuspected)
        => _drmWarningBanner.Visibility = isDrmSuspected ? ViewStates.Visible : ViewStates.Gone;

    private void RefreshStorageSummary()
    {
        try
        {
            var freeBytes = _host.DiskSpaceProbe.GetAvailableFreeSpaceBytes(_host.ModelsRootDirectory);
            var installedBytes = ModelCatalogPresenter.CalculateInstalledTotalBytes(_installedModels);
            _storageStatusText.Text = $"설치된 AI 모델: {FormatBytes(installedBytes)} · 기기 여유 공간: {FormatBytes(freeBytes)}";

            var denom = Math.Max(1L, installedBytes + freeBytes);
            var ratio = (int)Math.Clamp(Math.Round((installedBytes * 100.0) / denom), 0, 100);
            _storageUsageBar.Progress = ratio;
            UpdateKnoxTransferButtonsState();
        }
        catch (Exception ex)
        {
            _storageStatusText.Text = $"저장 공간 조회 실패: {ex.Message}";
        }
    }

    private LinearLayout BuildKnoxSecureFolderTransferCard()
    {
        var card = AndroidUiFactory.CreateSectionCard(this);
        card.AddView(AndroidUiFactory.CreateHeaderRow(
            this,
            AndroidUiFactory.CreateSectionHeader(this, "Knox 보안 폴더 · 로컬 모델 이동"),
            AndroidUiFactory.CreatePillBadge(this, "SAF 지원", Color.Rgb(30, 58, 138), Color.Rgb(191, 219, 254))));

        var guideText = AndroidUiFactory.CreateTextView(
            this,
            "중복 다운로드 없이 일반 프로필 ↔ 보안 폴더로 모델을 옮길 수 있습니다.\n1) [보안 폴더용 내보내기]로 공유 폴더(예: Download)에 복사\n2) 삼성 '내 파일'에서 해당 폴더를 보안 폴더로 이동\n3) 보안 폴더 앱에서 [폴더 일괄 임포트]로 한 번에 가져오기",
            12f,
            AndroidUiFactory.TextSecondary);
        guideText.SetPadding(0, AndroidUiFactory.DpToPx(this, 6), 0, AndroidUiFactory.DpToPx(this, 10));
        card.AddView(guideText);

        _knoxTransferProgressBar = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max = 100,
            Progress = 0,
            Visibility = ViewStates.Gone
        };
        AndroidUiFactory.StyleProgressBar(this, _knoxTransferProgressBar);
        _knoxTransferStatusLabel = AndroidUiFactory.CreateTextView(
            this,
            string.Empty,
            12f,
            Color.Rgb(253, 230, 138));
        _knoxTransferStatusLabel.Visibility = ViewStates.Gone;
        _knoxTransferStatusLabel.SetPadding(0, AndroidUiFactory.DpToPx(this, 4), 0, AndroidUiFactory.DpToPx(this, 8));
        card.AddView(_knoxTransferProgressBar);
        card.AddView(_knoxTransferStatusLabel);

        _exportModelsButton = AndroidUiFactory.CreateActionButton(this, "보안 폴더용 내보내기", Color.Rgb(14, 116, 144), compact: true);
        _exportModelsButton.Click += (_, _) =>
        {
            AndroidUiFactory.PerformSemanticHaptic(_exportModelsButton, SemanticHapticType.Confirm);
            LaunchSafExportTreePicker();
        };

        _batchImportModelsButton = AndroidUiFactory.CreateActionButton(this, "폴더 일괄 임포트", Color.Rgb(5, 150, 105), compact: true);
        _batchImportModelsButton.Click += (_, _) =>
        {
            AndroidUiFactory.PerformSemanticHaptic(_batchImportModelsButton, SemanticHapticType.Confirm);
            LaunchSafImportTreePicker();
        };
        card.AddView(AndroidUiFactory.CreateTwoColumnRow(this, _exportModelsButton, _batchImportModelsButton));

        _singleSafImportButton = AndroidUiFactory.CreateActionButton(this, "단일 모델 파일 직접 선택 임포트 (SAF)", Color.Rgb(51, 65, 85), compact: true);
        _singleSafImportButton.Click += (_, _) => ShowSingleModelSafPickerDialog();
        card.AddView(_singleSafImportButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = AndroidUiFactory.DpToPx(this, 8)
        });

        return card;
    }

    private void UpdateKnoxTransferButtonsState()
    {
        var installedCount = _installedModels.Count;
        var busy = _isKnoxTransferBusy || _isBatchPresetInstalling || _activeDownloads.HasActiveDownloads;
        _exportModelsButton.Text = installedCount > 0
            ? $"보안 폴더용 내보내기 ({installedCount}개)"
            : "보안 폴더용 내보내기";
        AndroidUiFactory.ApplyButtonEnabledState(_exportModelsButton, !busy && installedCount > 0);
        AndroidUiFactory.ApplyButtonEnabledState(_batchImportModelsButton, !busy && _manifest is not null);
        AndroidUiFactory.ApplyButtonEnabledState(_singleSafImportButton, !busy && _manifest is not null);
    }

    private void LaunchSafExportTreePicker()
    {
        if (_installedModels.Count == 0)
        {
            Toast.MakeText(this, "내보낼 설치된 모델이 없습니다. 먼저 모델을 다운로드해 주세요.", ToastLength.Short)?.Show();
            return;
        }

        Toast.MakeText(this, "모델을 복사할 공유 폴더(예: Download 내 새 폴더)를 선택해 주세요.", ToastLength.Long)?.Show();
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
#pragma warning disable CA1422
        StartActivityForResult(intent, RequestCodeSafExportTree);
#pragma warning restore CA1422
    }

    private void LaunchSafImportTreePicker()
    {
        if (_manifest is null || _manifest.Models.Count == 0)
        {
            Toast.MakeText(this, "모델 카탈로그를 불러오는 중입니다. 잠시 후 다시 시도해 주세요.", ToastLength.Short)?.Show();
            return;
        }

        Toast.MakeText(this, "모델 파일(.onnx/.gguf/tokens.txt)이 들어 있는 폴더를 선택해 주세요.", ToastLength.Long)?.Show();
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
#pragma warning disable CA1422
        StartActivityForResult(intent, RequestCodeSafImportTree);
#pragma warning restore CA1422
    }

    private void ShowSingleModelSafPickerDialog()
    {
        if (_manifest is null || _manifest.Models.Count == 0)
        {
            Toast.MakeText(this, "모델 카탈로그를 불러오는 중입니다.", ToastLength.Short)?.Show();
            return;
        }

        var models = _manifest.Models;
        var labels = models
            .Select(m => $"[{m.Category}] {m.DisplayName} ({FormatBytes(m.TotalRequiredBytes)})")
            .ToArray();

        new AlertDialog.Builder(this)
            .SetTitle("로컬/보안 폴더에서 임포트할 모델 선택")!
            .SetItems(labels, (_, e) =>
            {
                if (e.Which >= 0 && e.Which < models.Count)
                {
                    StartSafImportFlow(models[e.Which]);
                }
            })!
            .SetNegativeButton("취소", (_, _) => { })!
            .Show();
    }

    private void HandleSafExportTreeResult(Result resultCode, Intent? data)
    {
        var treeUri = resultCode == Result.Ok ? data?.Data : null;
        if (treeUri is null)
        {
            Toast.MakeText(this, "모델 내보내기가 취소되었습니다.", ToastLength.Short)?.Show();
            return;
        }

        _ = ExportInstalledModelsToTreeAsync(treeUri);
    }

    private async Task ExportInstalledModelsToTreeAsync(global::Android.Net.Uri treeUri)
    {
        if (_isKnoxTransferBusy)
        {
            return;
        }

        var plan = SafTransferCoordinator.BuildExportPlan(_installedModels);
        if (plan.Files.Count == 0)
        {
            Toast.MakeText(this, "복사할 모델 파일이 디스크에 없습니다.", ToastLength.Short)?.Show();
            return;
        }

        _isKnoxTransferBusy = true;
        RunOnUiThread(() =>
        {
            UpdateKnoxTransferButtonsState();
            _knoxTransferProgressBar.Visibility = ViewStates.Visible;
            _knoxTransferProgressBar.Progress = 0;
            _knoxTransferStatusLabel.Visibility = ViewStates.Visible;
            _knoxTransferStatusLabel.Text = $"대상 폴더 스캔 중... (총 {plan.Files.Count}개 파일 · {FormatBytes(plan.TotalBytes)})";
        });

        try
        {
            var existingChildren = await Task.Run(() => AndroidSafStreamSource.ListTreeChildren(this, treeUri)).ConfigureAwait(false);
            for (var i = 0; i < plan.Files.Count; i++)
            {
                var entry = plan.Files[i];
                var stepIndex = i + 1;
                var percent = (int)Math.Round((i * 100.0) / plan.Files.Count);
                RunOnUiThread(() =>
                {
                    _knoxTransferProgressBar.Progress = percent;
                    _knoxTransferStatusLabel.Text = $"내보내는 중 ({stepIndex}/{plan.Files.Count}): {entry.FileName} ({FormatBytes(entry.SizeBytes)})";
                });

                await AndroidSafStreamSource.ExportFileToTreeAsync(
                    this,
                    treeUri,
                    existingChildren,
                    entry.FileName,
                    entry.SourcePath).ConfigureAwait(false);
            }

            RunOnUiThread(() =>
            {
                _knoxTransferProgressBar.Progress = 100;
                _knoxTransferStatusLabel.Text = $"내보내기 완료: {plan.ModelCount}개 모델 ({plan.Files.Count}개 파일 · {FormatBytes(plan.TotalBytes)})";
                new AlertDialog.Builder(this)
                    .SetTitle("보안 폴더용 내보내기 완료")!
                    .SetMessage($"설치된 모델 {plan.ModelCount}개(총 {plan.Files.Count}개 파일, {FormatBytes(plan.TotalBytes)})를 선택한 폴더에 복사했습니다.\n\n다음 단계:\n1. 삼성 '내 파일' 앱에서 해당 폴더를 '보안 폴더로 이동/복사'하세요.\n2. 보안 폴더 안의 GalaxyLiveSubtitle 앱 → [모델] 탭 → [폴더 일괄 임포트]로 해당 폴더를 선택하면 재다운로드 없이 즉시 적용됩니다.")!
                    .SetPositiveButton("확인", (_, _) => { })!
                    .Show();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                _knoxTransferStatusLabel.Text = $"내보내기 실패: {ex.Message}";
                Toast.MakeText(this, $"모델 내보내기 실패: {ex.Message}", ToastLength.Long)?.Show();
            });
        }
        finally
        {
            _isKnoxTransferBusy = false;
            RunOnUiThread(UpdateKnoxTransferButtonsState);
        }
    }

    private void HandleSafImportTreeResult(Result resultCode, Intent? data)
    {
        var treeUri = resultCode == Result.Ok ? data?.Data : null;
        if (treeUri is null)
        {
            Toast.MakeText(this, "폴더 일괄 임포트가 취소되었습니다.", ToastLength.Short)?.Show();
            return;
        }

        _ = BatchImportModelsFromTreeAsync(treeUri);
    }

    private async Task BatchImportModelsFromTreeAsync(global::Android.Net.Uri treeUri)
    {
        if (_isKnoxTransferBusy || _manifest is null)
        {
            return;
        }

        _isKnoxTransferBusy = true;
        RunOnUiThread(() =>
        {
            UpdateKnoxTransferButtonsState();
            _knoxTransferProgressBar.Visibility = ViewStates.Visible;
            _knoxTransferProgressBar.Progress = 0;
            _knoxTransferStatusLabel.Visibility = ViewStates.Visible;
            _knoxTransferStatusLabel.Text = "선택한 폴더에서 AI 모델 파일을 찾는 중...";
        });

        try
        {
            var children = await Task.Run(() => AndroidSafStreamSource.ListTreeChildren(this, treeUri)).ConfigureAwait(false);
            var fileNameToUri = children.ToDictionary(
                static kv => kv.Key,
                static kv => kv.Value.ToString() ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);

            var matchResult = SafTransferCoordinator.MatchImportableModels(_manifest.Models, fileNameToUri);
            if (matchResult.MatchedModels.Count == 0)
            {
                var missingNote = matchResult.IncompleteModels.Count > 0
                    ? "\n\n동반 파일 누락:\n" + string.Join("\n", matchResult.IncompleteModels.Select(m => $"• {m.Descriptor.DisplayName}: {string.Join(", ", m.MissingFileNames)}"))
                    : string.Empty;

                RunOnUiThread(() =>
                {
                    _knoxTransferProgressBar.Visibility = ViewStates.Gone;
                    _knoxTransferStatusLabel.Text = "일치하는 모델 파일을 찾지 못했습니다.";
                    new AlertDialog.Builder(this)
                        .SetTitle("가져올 모델을 찾지 못했습니다")!
                        .SetMessage($"선택한 폴더(파일 {children.Count}개)에 카탈로그와 일치하는 완전한 모델 세트가 없습니다.{missingNote}")!
                        .SetPositiveButton("확인", (_, _) => { })!
                        .Show();
                });
                return;
            }

            var importedNames = new List<string>();
            var failedNotes = new List<string>();

            for (var i = 0; i < matchResult.MatchedModels.Count; i++)
            {
                var match = matchResult.MatchedModels[i];
                var stepIndex = i + 1;
                var totalModels = matchResult.MatchedModels.Count;
                RunOnUiThread(() =>
                {
                    _knoxTransferProgressBar.Progress = (int)Math.Round((i * 100.0) / totalModels);
                    _knoxTransferStatusLabel.Text = $"SHA-256 검증 임포트 중 ({stepIndex}/{totalModels}): {match.Descriptor.DisplayName}";
                });

                try
                {
                    var progress = new Progress<DownloadProgress>(p =>
                    {
                        RunOnUiThread(() =>
                        {
                            var overall = ((i + (p.Percentage / 100.0)) * 100.0) / totalModels;
                            _knoxTransferProgressBar.Progress = Math.Clamp((int)Math.Round(overall), 0, 100);
                            _knoxTransferStatusLabel.Text = $"({stepIndex}/{totalModels}) {FormatProgressText(p)}";
                        });
                    });

                    await _host.ModelManager.ImportModelFromSafAsync(
                        match.Descriptor,
                        match.PrimaryUri,
                        match.CompanionUris.Count > 0 ? match.CompanionUris : null,
                        progress).ConfigureAwait(false);
                    importedNames.Add(match.Descriptor.DisplayName);
                }
                catch (Exception ex)
                {
                    failedNotes.Add($"• {match.Descriptor.DisplayName}: {FormatTransferError(ex)}");
                }
            }

            _installedModels = await _host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);
            await _host.TryAutoActivateInstalledModelsAsync().ConfigureAwait(false);

            RunOnUiThread(() =>
            {
                _knoxTransferProgressBar.Progress = 100;
                _knoxTransferStatusLabel.Text = $"일괄 임포트 완료: {importedNames.Count}개 성공";
                RefreshStorageSummary();
                RefreshReadinessAndRuntimeViews();
                SyncViewingProfileSummary(_host.RuntimePreferences, _host.StyleSettings);
                RenderPresetBundles();
                RenderModelCards();

                var sb = new StringBuilder();
                sb.AppendLine($"성공적으로 가져온 모델 ({importedNames.Count}개):");
                foreach (var name in importedNames)
                {
                    sb.AppendLine($"✓ {name}");
                }

                if (matchResult.IncompleteModels.Count > 0)
                {
                    sb.AppendLine("\n동반 파일 누락으로 건너뛴 모델:");
                    foreach (var inc in matchResult.IncompleteModels)
                    {
                        sb.AppendLine($"• {inc.Descriptor.DisplayName} (누락: {string.Join(", ", inc.MissingFileNames)})");
                    }
                }

                if (failedNotes.Count > 0)
                {
                    sb.AppendLine("\n실패한 모델:");
                    foreach (var fail in failedNotes)
                    {
                        sb.AppendLine(fail);
                    }
                }

                new AlertDialog.Builder(this)
                    .SetTitle("보안 폴더 · 로컬 일괄 임포트 결과")!
                    .SetMessage(sb.ToString().TrimEnd())!
                    .SetPositiveButton("확인", (_, _) => { })!
                    .Show();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                _knoxTransferStatusLabel.Text = $"일괄 임포트 실패: {ex.Message}";
                Toast.MakeText(this, $"폴더 일괄 임포트 실패: {ex.Message}", ToastLength.Long)?.Show();
            });
        }
        finally
        {
            _isKnoxTransferBusy = false;
            RunOnUiThread(UpdateKnoxTransferButtonsState);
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
                this, "아직 기록된 자막이 없습니다. 실시간 자막을 시작하면 여기에 자동 누적됩니다.", 12.5f, AndroidUiFactory.TextMuted));
            return;
        }

        foreach (var entry in snapshot.TakeLast(MaxDisplayedHistoryRows).Reverse())
        {
            var rowText = FormatHistoryRowText(entry);
            var itemView = AndroidUiFactory.CreateTextView(this, rowText, 13f, Color.Rgb(226, 232, 240));
            itemView.SetMinimumHeight(AndroidUiFactory.DpToPx(this, 48));
            itemView.Gravity = GravityFlags.CenterVertical;
            itemView.Background = AndroidUiFactory.CreateRoundedBackground(
                AndroidUiFactory.SubSurface, AndroidUiFactory.DpToPx(this, 12));
            var pad = AndroidUiFactory.DpToPx(this, 10);
            itemView.SetPadding(pad, pad, pad, pad);
            itemView.Click += (_, _) =>
            {
                AndroidUiFactory.PerformSemanticHaptic(itemView, SemanticHapticType.Confirm);
                CopyToClipboard(rowText);
            };

            _historyListContainer.AddView(itemView, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = AndroidUiFactory.DpToPx(this, 6)
            });
        }
    }

    private void ConfirmClearHistory()
    {
        if (_host.HistoryStore.Count == 0)
        {
            Toast.MakeText(this, "비울 대본 히스토리가 없습니다.", ToastLength.Short)?.Show();
            return;
        }

        new AlertDialog.Builder(this)
            .SetTitle("대본 히스토리 비우기")!
            .SetMessage($"기록된 {_host.HistoryStore.Count}개 자막 문장을 모두 삭제할까요? 내보내기 전 삭제하면 복구할 수 없습니다.")!
            .SetPositiveButton("비우기", (_, _) =>
            {
                _host.HistoryStore.Clear();
                Toast.MakeText(this, "대본 히스토리를 비웠습니다.", ToastLength.Short)?.Show();
            })!
            .SetNegativeButton("취소", (_, _) => { })!
            .Show();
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
            RefreshReadinessAndRuntimeViews();
            RenderPresetBundles();
            RenderModelCards();
        });

    private void OnDrmSuspectedChanged(object? sender, bool isDrmSuspected)
        => RunOnUiThread(() => RefreshDrmBanner(isDrmSuspected));

    private void OnTranscriptHistoryChanged(object? sender, EventArgs e)
        => RunOnUiThread(RenderTranscriptHistory);

    private void OnHostStyleSettingsChanged(object? sender, OverlayStyleSettings updated)
        => RunOnUiThread(() => SyncStyleControlValues(updated));

    private void OnHostRuntimePreferencesChanged(object? sender, SubtitleRuntimePreferences updated)
    {
        RunOnUiThread(() =>
        {
            _suppressUiEvents = true;
            try
            {
                _setAudioSourceSelection((int)updated.AudioSource);
                _setLanguageHintSelection((int)updated.LanguageHint);
                _setPresetSelection((int)updated.Preset);
                _autoFallbackSwitch.Checked = updated.AutoFallbackToMicrophone;
                _micBoostSwitch.Checked = updated.MicrophoneSpeakerBoost;
                _soundEventSwitch.Checked = updated.ShowSoundEventLabels;
                _profanitySwitch.Checked = updated.MaskProfanity;
            }
            finally
            {
                _suppressUiEvents = false;
            }

            SyncViewingProfileSummary(updated, _host.StyleSettings);
            UpdateLiveStylePreview(_host.StyleSettings);
            RefreshReadinessAndRuntimeViews();
        });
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
                RefreshStorageSummary();
                RefreshReadinessAndRuntimeViews();
                SyncViewingProfileSummary(_host.RuntimePreferences, _host.StyleSettings);
                RenderPresetBundles();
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
                RefreshStorageSummary();
                RenderPresetBundles();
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

    private void RenderPresetBundles()
    {
        _presetBundlesContainer.RemoveAllViews();
        if (_manifest is null)
        {
            return;
        }

        var presets = ModelPresetCatalog.BuildPresets(_manifest.Models, _installedModels, _host.ActiveSelection);
        foreach (var preset in presets)
        {
            var card = new LinearLayout(this)
            {
                Orientation = Orientation.Vertical,
                Background = AndroidUiFactory.CreateRoundedBackground(
                    AndroidUiFactory.SubSurface,
                    AndroidUiFactory.DpToPx(this, 16),
                    preset.IsFullyActive ? Color.Rgb(16, 185, 129) : AndroidUiFactory.CardStroke,
                    AndroidUiFactory.DpToPx(this, preset.IsFullyActive ? 1.5f : 1))
            };
            var pad = AndroidUiFactory.DpToPx(this, 14);
            card.SetPadding(pad, pad, pad, pad);
            card.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = AndroidUiFactory.DpToPx(this, 10)
            };

            var badgeBg = preset.IsFullyActive ? AndroidUiFactory.SuccessBg : Color.Rgb(14, 74, 110);
            var badgeFg = preset.IsFullyActive ? AndroidUiFactory.SuccessFg : Color.Rgb(186, 230, 253);
            var badgeText = preset.IsFullyActive ? "✓ 사용 중" : preset.BadgeText;

            card.AddView(AndroidUiFactory.CreateHeaderRow(
                this,
                AndroidUiFactory.CreateTextView(this, preset.Title, 15f, Color.White, bold: true),
                AndroidUiFactory.CreatePillBadge(this, badgeText, badgeBg, badgeFg)));

            var summary = AndroidUiFactory.CreateTextView(this, preset.Summary, 12.5f, AndroidUiFactory.TextSecondary);
            summary.SetPadding(0, AndroidUiFactory.DpToPx(this, 4), 0, AndroidUiFactory.DpToPx(this, 4));
            card.AddView(summary);

            card.AddView(AndroidUiFactory.CreateTextView(this, preset.RationaleHint, 11.5f, AndroidUiFactory.AccentCyan));
            var limitView = AndroidUiFactory.CreateTextView(this, preset.LimitationHint, 11.5f, AndroidUiFactory.TextMuted);
            limitView.SetPadding(0, AndroidUiFactory.DpToPx(this, 2), 0, AndroidUiFactory.DpToPx(this, 8));
            card.AddView(limitView);

            if (!preset.IsFullyActive)
            {
                var captured = preset;
                var btnText = preset.IsFullyInstalled
                    ? "이 조합으로 즉시 전환 (Hot-Swap)"
                    : $"원터치 설치 및 적용 (추가 {FormatBytes(preset.MissingBytes)})";
                var btnColor = preset.IsFullyInstalled ? Color.Rgb(5, 150, 105) : AndroidUiFactory.AccentBlue;
                var actionBtn = AndroidUiFactory.CreateActionButton(this, btnText, btnColor);
                AndroidUiFactory.ApplyButtonEnabledState(actionBtn, !_isBatchPresetInstalling && !_activeDownloads.HasActiveDownloads);
                actionBtn.Click += (_, _) =>
                {
                    AndroidUiFactory.PerformSemanticHaptic(actionBtn, SemanticHapticType.Confirm);
                    _ = InstallAndActivatePresetAsync(captured);
                };
                card.AddView(actionBtn, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent,
                    ViewGroup.LayoutParams.WrapContent));
            }

            _presetBundlesContainer.AddView(card);
        }
    }

    private async Task InstallAndActivatePresetAsync(ModelScenarioPreset preset)
    {
        if (_isBatchPresetInstalling)
        {
            return;
        }

        _isBatchPresetInstalling = true;
        RunOnUiThread(() =>
        {
            RefreshReadinessAndRuntimeViews();
            RenderPresetBundles();
        });

        try
        {
            foreach (var missing in preset.MissingModels)
            {
                await ExecuteModelTransferCoreAsync(
                    missing,
                    progress => _host.ModelManager.DownloadModelAsync(missing, progress)).ConfigureAwait(false);
            }

            _installedModels = await _host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);

            foreach (var descriptor in preset.Models)
            {
                var activeSelection = _host.ActiveSelection;
                var alreadyActive = (descriptor.Category.SupportsVad() && string.Equals(activeSelection.ActiveVadModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase)) ||
                                    (descriptor.Category.SupportsStt() && string.Equals(activeSelection.ActiveSttModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase)) ||
                                    (descriptor.Category.SupportsTranslation() && string.Equals(activeSelection.ActiveTranslationModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase));
                if (alreadyActive)
                {
                    continue;
                }

                var record = _installedModels.FirstOrDefault(r =>
                    string.Equals(r.ModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase));
                if (record is not null)
                {
                    await _host.ActivateAndPersistModelAsync(record, descriptor).ConfigureAwait(false);
                }
            }

            RunOnUiThread(() =>
            {
                Toast.MakeText(this, $"'{preset.Title}' 조합 설치 및 활성화 완료!", ToastLength.Short)?.Show();
            });
        }
        catch (Exception ex)
        {
            var readable = FormatTransferError(ex);
            RunOnUiThread(() =>
            {
                Toast.MakeText(this, $"추천 조합 설치 중단: {readable}", ToastLength.Long)?.Show();
            });
        }
        finally
        {
            _isBatchPresetInstalling = false;
            RunOnUiThread(() =>
            {
                RefreshStorageSummary();
                RefreshReadinessAndRuntimeViews();
                SyncViewingProfileSummary(_host.RuntimePreferences, _host.StyleSettings);
                RenderPresetBundles();
                RenderModelCards();
            });
        }
    }

    private void RenderModelCards()
    {
        _modelsContainer.RemoveAllViews();
        _downloadProgressViews.Clear();

        if (_manifest is null || _manifest.Models.Count == 0)
        {
            _modelsContainer.AddView(AndroidUiFactory.CreateTextView(this, "표시할 모델 카탈로그가 없습니다.", 13f, AndroidUiFactory.TextMuted));
            return;
        }

        var allCards = ModelCatalogPresenter.BuildCards(
            catalogModels: _manifest.Models,
            installedModels: _installedModels,
            activeSelection: _host.ActiveSelection,
            activeDownloads: _activeDownloads.GetSnapshot(),
            isPipelineRunning: _host.IsRunning);

        var cards = ModelCatalogPresenter.FilterByCategory(allCards, _selectedModelCategoryFilter);

        ModelCategory? currentGroup = null;
        foreach (var card in cards)
        {
            if (currentGroup != card.Descriptor.Category)
            {
                currentGroup = card.Descriptor.Category;
                var groupTitle = currentGroup switch
                {
                    ModelCategory.Vad => "VAD · 음성 활동 감지",
                    ModelCategory.Stt => "STT · 다국어 음성 인식",
                    ModelCategory.Mt => "MT · 실시간 번역 LLM",
                    ModelCategory.Omni => "OMNI · 통합 모델",
                    _ => currentGroup.Value.ToString()
                };
                var groupView = AndroidUiFactory.CreateTextView(this, groupTitle, 13f, AndroidUiFactory.AccentCyan, bold: true);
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
                AndroidUiFactory.SubSurface,
                AndroidUiFactory.DpToPx(this, 16),
                strokeColor: card.Status == ModelInstallStatus.Active ? Color.Rgb(16, 185, 129) : AndroidUiFactory.CardStroke,
                strokeWidthPx: AndroidUiFactory.DpToPx(this, card.Status == ModelInstallStatus.Active ? 1.5f : 1))
        };
        var pad = AndroidUiFactory.DpToPx(this, 14);
        container.SetPadding(pad, pad, pad, pad);
        container.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = AndroidUiFactory.DpToPx(this, 10)
        };

        var (badgeBg, badgeFg) = card.Status switch
        {
            ModelInstallStatus.Active => (AndroidUiFactory.SuccessBg, AndroidUiFactory.SuccessFg),
            ModelInstallStatus.Installed => (Color.Rgb(30, 58, 138), Color.Rgb(191, 219, 254)),
            ModelInstallStatus.Downloading => (Color.Rgb(120, 53, 15), Color.Rgb(253, 230, 138)),
            _ => (Color.Rgb(51, 65, 85), Color.Rgb(203, 213, 225))
        };
        var titlePrefix = descriptor.IsDefault ? "★ " : string.Empty;
        container.AddView(AndroidUiFactory.CreateHeaderRow(
            this,
            AndroidUiFactory.CreateTextView(this, $"{titlePrefix}{descriptor.DisplayName}", 14.5f, Color.White, bold: true),
            AndroidUiFactory.CreatePillBadge(this, card.StatusBadgeText, badgeBg, badgeFg)));

        // Plain-language description from manifest (Amershi CHI '19 G1/G2)
        if (!string.IsNullOrWhiteSpace(descriptor.Description))
        {
            var descView = AndroidUiFactory.CreateTextView(this, descriptor.Description, 12.5f, AndroidUiFactory.TextSecondary);
            descView.SetPadding(0, AndroidUiFactory.DpToPx(this, 4), 0, 0);
            container.AddView(descView);
        }

        var langSummary = descriptor.SupportedLanguages.Count > 0
            ? $" · 언어: {string.Join("/", descriptor.SupportedLanguages)}"
            : string.Empty;
        var ramSummary = descriptor.MinRamMb > 0 ? $" · 권장 RAM {descriptor.MinRamMb}MB+" : string.Empty;
        var metaText = AndroidUiFactory.CreateTextView(
            this,
            $"크기 {FormatBytes(descriptor.TotalRequiredBytes)}{langSummary}{ramSummary}",
            11.5f,
            AndroidUiFactory.TextMuted);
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

        // Contextual State-Only Actions (eliminates 4-button disabled walls — NN/g)
        switch (card.Status)
        {
            case ModelInstallStatus.NotInstalled:
                var downloadBtn = AndroidUiFactory.CreateActionButton(this, "다운로드", AndroidUiFactory.AccentBlue, compact: true);
                downloadBtn.Click += (_, _) => _ = ExecuteModelTransferAsync(
                    descriptor,
                    progress => _host.ModelManager.DownloadModelAsync(descriptor, progress),
                    successMessage: $"'{descriptor.DisplayName}' 설치가 완료되었습니다.",
                    failurePrefix: $"다운로드 실패 ({descriptor.DisplayName})");

                var safBtn = AndroidUiFactory.CreateActionButton(this, "보안 폴더 임포트", Color.Rgb(71, 85, 105), compact: true);
                safBtn.Click += (_, _) => StartSafImportFlow(descriptor);
                container.AddView(AndroidUiFactory.CreateTwoColumnRow(this, downloadBtn, safBtn, topMarginDp: 4));
                break;

            case ModelInstallStatus.Installed:
                var activateBtn = AndroidUiFactory.CreateActionButton(this, "Hot-Swap 활성화", Color.Rgb(5, 150, 105), compact: true);
                activateBtn.Click += (_, _) =>
                {
                    if (card.InstalledRecord is not null)
                    {
                        AndroidUiFactory.PerformSemanticHaptic(activateBtn, SemanticHapticType.Confirm);
                        _ = ActivateModelHotSwapAsync(card.InstalledRecord, descriptor);
                    }
                };

                var deleteBtn = AndroidUiFactory.CreateActionButton(this, "삭제", Color.Rgb(185, 28, 28), compact: true);
                deleteBtn.Click += (_, _) =>
                {
                    if (card.InstalledRecord is not null)
                    {
                        ConfirmDeleteModel(card.InstalledRecord, descriptor);
                    }
                };
                container.AddView(AndroidUiFactory.CreateTwoColumnRow(this, activateBtn, deleteBtn, topMarginDp: 4));
                break;

            case ModelInstallStatus.Active:
                if (card.CanDelete && card.InstalledRecord is not null)
                {
                    var activeDeleteBtn = AndroidUiFactory.CreateActionButton(this, "언로드 후 삭제", Color.Rgb(153, 27, 27), compact: true);
                    activeDeleteBtn.Click += (_, _) => ConfirmDeleteModel(card.InstalledRecord, descriptor);
                    container.AddView(activeDeleteBtn, new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent,
                        ViewGroup.LayoutParams.WrapContent)
                    {
                        TopMargin = AndroidUiFactory.DpToPx(this, 4)
                    });
                }
                else
                {
                    container.AddView(AndroidUiFactory.CreateTextView(
                        this,
                        "실시간 자막 실행 중에는 활성 모델을 삭제할 수 없습니다. 중지 후 삭제할 수 있어요.",
                        11.5f,
                        AndroidUiFactory.TextMuted));
                }
                break;
        }

        return container;
    }

    private void ConfirmDeleteModel(InstalledModelRecord record, ModelDescriptor descriptor)
    {
        new AlertDialog.Builder(this)
            .SetTitle("모델 삭제 확인")!
            .SetMessage($"'{descriptor.DisplayName}' ({FormatBytes(record.TotalSizeBytes)}) 파일을 기기에서 삭제할까요?\n다시 사용하려면 재다운로드가 필요합니다.")!
            .SetPositiveButton("삭제", (_, _) => _ = DeleteInstalledModelAsync(record))!
            .SetNegativeButton("취소", (_, _) => { })!
            .Show();
    }

    private async Task ExecuteModelTransferAsync(
        ModelDescriptor descriptor,
        Func<IProgress<DownloadProgress>, Task> transferOperation,
        string successMessage,
        string failurePrefix)
    {
        try
        {
            await ExecuteModelTransferCoreAsync(descriptor, transferOperation).ConfigureAwait(false);
            await _host.TryAutoActivateInstalledModelsAsync().ConfigureAwait(false);

            RunOnUiThread(() =>
            {
                RefreshStorageSummary();
                RefreshReadinessAndRuntimeViews();
                SyncViewingProfileSummary(_host.RuntimePreferences, _host.StyleSettings);
                RenderPresetBundles();
                RenderModelCards();
                Toast.MakeText(this, successMessage, ToastLength.Short)?.Show();
            });
        }
        catch (Exception ex)
        {
            var readableError = FormatTransferError(ex);
            RunOnUiThread(() =>
            {
                RefreshStorageSummary();
                RefreshReadinessAndRuntimeViews();
                SyncViewingProfileSummary(_host.RuntimePreferences, _host.StyleSettings);
                RenderPresetBundles();
                RenderModelCards();
                Toast.MakeText(this, $"{failurePrefix}: {readableError}", ToastLength.Long)?.Show();
            });
        }
    }

    private async Task ExecuteModelTransferCoreAsync(
        ModelDescriptor descriptor,
        Func<IProgress<DownloadProgress>, Task> transferOperation)
    {
        var initialProgress = new DownloadProgress(
            descriptor.Id,
            descriptor.FileName,
            0,
            descriptor.TotalRequiredBytes,
            0,
            DownloadPhase.CheckingStorage);
        var transferToken = _activeDownloads.BeginTransfer(descriptor.Id, initialProgress);
        RunOnUiThread(() =>
        {
            RefreshReadinessAndRuntimeViews();
            RenderPresetBundles();
            RenderModelCards();
        });

        var progress = new Progress<DownloadProgress>(p =>
        {
            if (!_activeDownloads.TryReportProgress(descriptor.Id, transferToken, p))
            {
                return;
            }

            RunOnUiThread(() =>
            {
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
        }
        finally
        {
            _activeDownloads.CompleteTransfer(descriptor.Id, transferToken);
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
                RenderPresetBundles();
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
                RefreshReadinessAndRuntimeViews();
                RefreshStorageSummary();
                RenderPresetBundles();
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

    private sealed class ShellWindowInsetsListener : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        private readonly WeakReference<SettingsActivity>? _ownerRef;

        public ShellWindowInsetsListener(SettingsActivity owner)
            : base()
        {
            _ownerRef = new WeakReference<SettingsActivity>(owner);
        }

        public ShellWindowInsetsListener()
            : base()
        {
        }

        public ShellWindowInsetsListener(IntPtr javaReference, JniHandleOwnership transfer)
            : base(javaReference, transfer)
        {
        }

        public WindowInsets OnApplyWindowInsets(View? v, WindowInsets? insets)
        {
            if (insets is null)
            {
                return insets!;
            }

            if (_ownerRef is null || !_ownerRef.TryGetTarget(out var owner) || owner.IsDestroyed || owner.IsFinishing)
            {
                return insets;
            }

            try
            {
                int left;
                int top;
                int right;
                int bottom;

                if (OperatingSystem.IsAndroidVersionAtLeast(30))
                {
                    var bars = insets.GetInsets(
                        WindowInsets.Type.SystemBars() |
                        WindowInsets.Type.DisplayCutout() |
                        WindowInsets.Type.Ime());
                    if (bars is null)
                    {
                        return insets;
                    }

                    left = bars.Left;
                    top = bars.Top;
                    right = bars.Right;
                    bottom = bars.Bottom;
                }
                else
                {
#pragma warning disable CA1422
                    left = insets.SystemWindowInsetLeft;
                    top = insets.SystemWindowInsetTop;
                    right = insets.SystemWindowInsetRight;
                    bottom = insets.SystemWindowInsetBottom;
#pragma warning restore CA1422
                }

                owner.ApplySystemBarInsets(left, top, right, bottom);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("SettingsActivity", $"OnApplyWindowInsets skipped: {ex.Message}");
            }

            return insets;
        }
    }

    private sealed class PendingSafImportSession(ModelDescriptor descriptor)
    {
        public ModelDescriptor Descriptor { get; } = descriptor;
        public string? PrimaryContentUri { get; set; }
        public Dictionary<string, string> CompanionUris { get; } = new(StringComparer.Ordinal);
        public int NextCompanionIndex { get; set; }
    }
}
