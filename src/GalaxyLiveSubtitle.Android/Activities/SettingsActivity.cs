using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Provider;
using Android.Util;
using Android.Views;
using Android.Widget;
using GalaxyLiveSubtitle.Android.Runtime;
using GalaxyLiveSubtitle.Android.Services;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Activities;

/// <summary>
/// One UI dark-friendly main control panel and plugin model manager for Galaxy Live Subtitle.
/// Handles permissions, overlay style &amp; drag controls, catalog downloads, Samsung Knox SAF import,
/// and zero-OOM model Hot-Swap activation.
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

    private SubtitleRuntimeHost _host = null!;
    private readonly Dictionary<string, DownloadProgress> _activeDownloads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (ProgressBar Bar, TextView Label)> _downloadProgressViews = new(StringComparer.OrdinalIgnoreCase);

    private ModelsManifest? _manifest;
    private IReadOnlyList<InstalledModelRecord> _installedModels = [];
    private PendingSafImportSession? _pendingSafImport;
    private bool _suppressUiEvents;

    private TextView _runtimeStatusBadge = null!;
    private TextView _permissionStatusText = null!;
    private Button _overlayPermissionButton = null!;
    private Button _runtimePermissionsButton = null!;
    private Button _toggleServiceButton = null!;
    private Switch _dragModeSwitch = null!;
    private TextView _fontSizeLabel = null!;
    private SeekBar _fontSizeSeekBar = null!;
    private TextView _alphaLabel = null!;
    private SeekBar _alphaSeekBar = null!;
    private TextView _storageStatusText = null!;
    private Button _refreshCatalogButton = null!;
    private LinearLayout _modelsContainer = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _host = SubtitleRuntimeHost.GetOrCreate(this);

        BuildUi();
        BindInitialStyleControls();

        _host.RuntimeStateChanged += OnRuntimeStateChanged;
        _host.StyleSettingsChanged += OnHostStyleSettingsChanged;

        _ = InitializeModelCatalogAsync();
    }

    protected override void OnResume()
    {
        base.OnResume();
        RefreshPermissionAndRuntimeViews();
        RefreshFreeStorageLabel();
    }

    protected override void OnDestroy()
    {
        _host.RuntimeStateChanged -= OnRuntimeStateChanged;
        _host.StyleSettingsChanged -= OnHostStyleSettingsChanged;
        base.OnDestroy();
    }

#pragma warning disable CA1422
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
#pragma warning restore CA1422

        if (requestCode == RequestCodeSafDocument)
        {
            HandleSafPickerResult(resultCode, data);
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

        var root = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };
        var outerPad = Dp(16);
        root.SetPadding(outerPad, Dp(24), outerPad, Dp(36));

        // Header
        var headerRow = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal
        };
        headerRow.SetGravity(GravityFlags.CenterVertical);

        var titleCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleText = CreateTextView("Galaxy Live Subtitle", 22f, Color.White, bold: true);
        var subtitleText = CreateTextView("100% 온디바이스 실시간 번역 자막 (Sherpa-ONNX + LLamaSharp)", 12.5f, Color.Rgb(148, 163, 184));
        titleCol.AddView(titleText);
        titleCol.AddView(subtitleText);
        headerRow.AddView(titleCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        _runtimeStatusBadge = CreatePillBadge("대기 중", Color.Rgb(51, 65, 85), Color.Rgb(226, 232, 240));
        headerRow.AddView(_runtimeStatusBadge);
        root.AddView(headerRow);

        // Card 1: Runtime & Permissions
        var controlCard = CreateCardContainer();
        controlCard.AddView(CreateSectionHeader("실시간 자막 제어 및 권한"));

        _permissionStatusText = CreateTextView("권한 상태를 확인하는 중...", 13f, Color.Rgb(203, 213, 225));
        _permissionStatusText.SetPadding(0, Dp(6), 0, Dp(10));
        controlCard.AddView(_permissionStatusText);

        var permButtonsRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _overlayPermissionButton = CreateActionButton("오버레이 권한 설정", Color.Rgb(30, 58, 138));
        _overlayPermissionButton.Click += (_, _) => OpenOverlayPermissionSettings();

        _runtimePermissionsButton = CreateActionButton("오디오/알림 권한 요청", Color.Rgb(51, 65, 85));
        _runtimePermissionsButton.Click += (_, _) => RequestAudioAndNotificationPermissions();

        permButtonsRow.AddView(_overlayPermissionButton, WeightedButtonParams(endMarginDp: 8));
        permButtonsRow.AddView(_runtimePermissionsButton, WeightedButtonParams());
        controlCard.AddView(permButtonsRow);

        _toggleServiceButton = CreateActionButton("실시간 자막 시작", Color.Rgb(14, 165, 233));
        _toggleServiceButton.Click += (_, _) => OnToggleServiceClicked();
        var startBtnParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = Dp(12)
        };
        controlCard.AddView(_toggleServiceButton, startBtnParams);
        root.AddView(controlCard);

        // Card 2: Overlay Style & Drag Mode
        var styleCard = CreateCardContainer();
        styleCard.AddView(CreateSectionHeader("자막 오버레이 스타일 & 위치"));

        _dragModeSwitch = new Switch(this)
        {
            Text = "자막 위치 드래그 이동 모드 (잠금 해제 시 터치 이동)"
        };
        _dragModeSwitch.SetTextColor(Color.Rgb(226, 232, 240));
        _dragModeSwitch.SetTextSize(ComplexUnitType.Sp, 14f);
        _dragModeSwitch.SetPadding(0, Dp(10), 0, Dp(12));
        _dragModeSwitch.CheckedChange += (_, e) =>
        {
            if (_suppressUiEvents)
            {
                return;
            }

            _host.SetDragEditMode(e.IsChecked);
        };
        styleCard.AddView(_dragModeSwitch);

        _fontSizeLabel = CreateTextView("글자 크기: 20 sp", 13.5f, Color.Rgb(203, 213, 225));
        styleCard.AddView(_fontSizeLabel);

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

            var nextFontSp = OverlayStyleSettings.MinFontSizeSp + e.Progress;
            var updated = _host.UpdateStyleSettings(s => s with { FontSizeSp = nextFontSp });
            UpdateStyleLabels(updated);
        };
        styleCard.AddView(_fontSizeSeekBar);

        _alphaLabel = CreateTextView("배경 불투명도: 72%", 13.5f, Color.Rgb(203, 213, 225));
        _alphaLabel.SetPadding(0, Dp(10), 0, 0);
        styleCard.AddView(_alphaLabel);

        _alphaSeekBar = new SeekBar(this)
        {
            Max = OverlayStyleSettings.MaxBackgroundAlphaPercent
        };
        _alphaSeekBar.ProgressChanged += (_, e) =>
        {
            if (_suppressUiEvents || !e.FromUser)
            {
                return;
            }

            var updated = _host.UpdateStyleSettings(s => s with { BackgroundAlphaPercent = e.Progress });
            UpdateStyleLabels(updated);
        };
        styleCard.AddView(_alphaSeekBar);
        root.AddView(styleCard);

        // Card 3: Plugin Model Manager
        var modelsCard = CreateCardContainer();
        var modelsHeaderRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        modelsHeaderRow.SetGravity(GravityFlags.CenterVertical);

        var modelsHeaderCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        modelsHeaderCol.AddView(CreateSectionHeader("플러그인 AI 모델 매니저"));
        _storageStatusText = CreateTextView("여유 저장 공간 계산 중...", 12.5f, Color.Rgb(148, 163, 184));
        modelsHeaderCol.AddView(_storageStatusText);

        _refreshCatalogButton = CreateActionButton("카탈로그 새로고침", Color.Rgb(51, 65, 85));
        _refreshCatalogButton.Click += (_, _) => _ = RefreshCatalogFromRemoteAsync();

        modelsHeaderRow.AddView(modelsHeaderCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        modelsHeaderRow.AddView(_refreshCatalogButton);
        modelsCard.AddView(modelsHeaderRow);

        _modelsContainer = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };
        _modelsContainer.SetPadding(0, Dp(12), 0, 0);
        modelsCard.AddView(_modelsContainer);

        root.AddView(modelsCard);

        scrollView.AddView(root);
        SetContentView(scrollView);
    }

    private void BindInitialStyleControls()
    {
        var style = _host.StyleSettings;
        _suppressUiEvents = true;
        try
        {
            _dragModeSwitch.Checked = style.IsDragEditMode;
            _fontSizeSeekBar.Progress = (int)Math.Round(style.FontSizeSp - OverlayStyleSettings.MinFontSizeSp);
            _alphaSeekBar.Progress = style.BackgroundAlphaPercent;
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
        var hasNotifications = !OperatingSystem.IsAndroidVersionAtLeast(33)
                               || CheckSelfPermission(Manifest.Permission.PostNotifications) == Permission.Granted;

        _permissionStatusText.Text =
            $"오버레이 권한: {(hasOverlay ? "허용됨" : "필요")}  |  오디오 권한: {(hasRecordAudio ? "허용됨" : "필요")}  |  알림 권한: {(hasNotifications ? "허용됨" : "필요")}";

        _overlayPermissionButton.Enabled = !hasOverlay;
        _runtimePermissionsButton.Enabled = !(hasRecordAudio && hasNotifications);

        var isRunning = _host.IsRunning;
        _runtimeStatusBadge.Text = isRunning ? "실행 중" : "대기 중";
        SetPillColor(
            _runtimeStatusBadge,
            isRunning ? Color.Rgb(6, 95, 70) : Color.Rgb(51, 65, 85),
            isRunning ? Color.Rgb(167, 243, 208) : Color.Rgb(226, 232, 240));

        _toggleServiceButton.Text = isRunning ? "실시간 자막 중지" : "실시간 자막 시작";
        SetButtonColor(_toggleServiceButton, isRunning ? Color.Rgb(220, 38, 38) : Color.Rgb(14, 165, 233));
    }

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

    private void OnRuntimeStateChanged(object? sender, bool isRunning)
        => RunOnUiThread(RefreshPermissionAndRuntimeViews);

    private void OnHostStyleSettingsChanged(object? sender, OverlayStyleSettings updated)
    {
        RunOnUiThread(() =>
        {
            _suppressUiEvents = true;
            try
            {
                _dragModeSwitch.Checked = updated.IsDragEditMode;
                UpdateStyleLabels(updated);
            }
            finally
            {
                _suppressUiEvents = false;
            }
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
            OpenOverlayPermissionSettings();
            return;
        }

        if (!_host.HasRequiredModelsInstalled)
        {
            Toast.MakeText(this, "VAD/STT/번역 모델을 설치하거나 보안 폴더에서 임포트해 주세요.", ToastLength.Long)?.Show();
            return;
        }

        StartActivity(new Intent(this, typeof(MediaProjectionTrampolineActivity)));
    }

    private void OpenOverlayPermissionSettings()
    {
        var intent = new Intent(
            Settings.ActionManageOverlayPermission,
            global::Android.Net.Uri.Parse($"package:{PackageName}"));
        StartActivity(intent);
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
        RunOnUiThread(() => _refreshCatalogButton.Enabled = false);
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
            RunOnUiThread(() => _refreshCatalogButton.Enabled = true);
        }
    }

    private void RenderModelCards()
    {
        _modelsContainer.RemoveAllViews();
        _downloadProgressViews.Clear();

        if (_manifest is null || _manifest.Models.Count == 0)
        {
            _modelsContainer.AddView(CreateTextView("표시할 모델 카탈로그가 없습니다.", 13f, Color.Rgb(148, 163, 184)));
            return;
        }

        var cards = ModelCatalogPresenter.BuildCards(
            catalogModels: _manifest.Models,
            installedModels: _installedModels,
            activeSelection: _host.ActiveSelection,
            activeDownloads: _activeDownloads);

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
                var groupView = CreateTextView(groupTitle, 13f, Color.Rgb(56, 189, 248), bold: true);
                groupView.SetPadding(0, Dp(10), 0, Dp(6));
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
            Background = CreateRoundedBackground(Color.Rgb(26, 34, 46), Dp(12), strokeColor: Color.Rgb(51, 65, 85), strokeWidthPx: Dp(1))
        };
        var pad = Dp(12);
        container.SetPadding(pad, pad, pad, pad);
        var cardParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(10)
        };
        container.LayoutParameters = cardParams;

        // Top row: Name + status badge
        var topRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);

        var nameText = CreateTextView($"{descriptor.DisplayName}  v{descriptor.Version}", 15f, Color.White, bold: true);
        topRow.AddView(nameText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var (badgeBg, badgeFg) = card.Status switch
        {
            ModelInstallStatus.Active => (Color.Rgb(6, 95, 70), Color.Rgb(167, 243, 208)),
            ModelInstallStatus.Installed => (Color.Rgb(30, 58, 138), Color.Rgb(191, 219, 254)),
            ModelInstallStatus.Downloading => (Color.Rgb(120, 53, 15), Color.Rgb(253, 230, 138)),
            _ => (Color.Rgb(51, 65, 85), Color.Rgb(203, 213, 225))
        };
        topRow.AddView(CreatePillBadge(card.StatusBadgeText, badgeBg, badgeFg));
        container.AddView(topRow);

        var gpuSummary = descriptor.RecommendedGpuLayerCount > 0
            ? $"권장 GPU 레이어: {descriptor.RecommendedGpuLayerCount}"
            : "CPU/NPU 경량 추론";
        var companionNote = card.RequiresCompanionFiles
            ? $" · 보조 파일: {string.Join(", ", descriptor.CompanionFiles.Select(static c => c.FileName))}"
            : string.Empty;
        var metaText = CreateTextView(
            $"크기: {FormatBytes(descriptor.TotalRequiredBytes)} · {descriptor.EngineType} · {gpuSummary}{companionNote}",
            12f,
            Color.Rgb(148, 163, 184));
        metaText.SetPadding(0, Dp(4), 0, Dp(8));
        container.AddView(metaText);

        // Progress bar (visible while downloading or importing)
        var progressBar = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max = 100,
            Progress = card.ActiveProgress is not null ? (int)Math.Round(card.ActiveProgress.Percentage) : 0,
            Visibility = card.Status == ModelInstallStatus.Downloading ? ViewStates.Visible : ViewStates.Gone
        };
        var progressLabel = CreateTextView(
            card.ActiveProgress is not null ? FormatProgressText(card.ActiveProgress) : string.Empty,
            11.5f,
            Color.Rgb(253, 230, 138));
        progressLabel.Visibility = card.Status == ModelInstallStatus.Downloading ? ViewStates.Visible : ViewStates.Gone;
        container.AddView(progressBar);
        container.AddView(progressLabel);
        _downloadProgressViews[descriptor.Id] = (progressBar, progressLabel);

        // Row 1 buttons: Download + Knox SAF Import
        var row1 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var downloadBtn = CreateActionButton("다운로드", Color.Rgb(2, 132, 199));
        downloadBtn.Enabled = card.CanDownload;
        downloadBtn.Alpha = card.CanDownload ? 1f : 0.45f;
        downloadBtn.Click += (_, _) => _ = DownloadModelAsync(descriptor);

        var safBtn = CreateActionButton("보안 폴더/로컬 임포트 (SAF)", Color.Rgb(71, 85, 105));
        safBtn.Enabled = card.CanImportSaf;
        safBtn.Alpha = card.CanImportSaf ? 1f : 0.45f;
        safBtn.Click += (_, _) => StartSafImportFlow(descriptor);

        row1.AddView(downloadBtn, WeightedButtonParams(endMarginDp: 8));
        row1.AddView(safBtn, WeightedButtonParams());
        container.AddView(row1, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = Dp(8)
        });

        // Row 2 buttons: Hot-Swap Activate + Delete
        var row2 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var activateBtn = CreateActionButton("Hot-Swap 활성화", Color.Rgb(5, 150, 105));
        activateBtn.Enabled = card.CanActivateHotSwap;
        activateBtn.Alpha = card.CanActivateHotSwap ? 1f : 0.45f;
        activateBtn.Click += (_, _) =>
        {
            if (card.InstalledRecord is not null)
            {
                _ = ActivateModelHotSwapAsync(card.InstalledRecord, descriptor);
            }
        };

        var deleteBtn = CreateActionButton("삭제", Color.Rgb(185, 28, 28));
        deleteBtn.Enabled = card.CanDelete;
        deleteBtn.Alpha = card.CanDelete ? 1f : 0.45f;
        deleteBtn.Click += (_, _) =>
        {
            if (card.InstalledRecord is not null)
            {
                _ = DeleteInstalledModelAsync(card.InstalledRecord);
            }
        };

        row2.AddView(activateBtn, WeightedButtonParams(endMarginDp: 8));
        row2.AddView(deleteBtn, WeightedButtonParams());
        container.AddView(row2, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = Dp(6)
        });

        return container;
    }

    private async Task DownloadModelAsync(ModelDescriptor descriptor)
    {
        var initial = new DownloadProgress(descriptor.Id, descriptor.FileName, 0, descriptor.TotalRequiredBytes, 0, DownloadPhase.CheckingStorage);
        _activeDownloads[descriptor.Id] = initial;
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
            await _host.ModelManager.DownloadModelAsync(descriptor, progress).ConfigureAwait(false);
            _installedModels = await _host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);
            await _host.TryAutoActivateInstalledModelsAsync().ConfigureAwait(false);

            RunOnUiThread(() =>
            {
                _activeDownloads.Remove(descriptor.Id);
                RefreshFreeStorageLabel();
                RenderModelCards();
                Toast.MakeText(this, $"'{descriptor.DisplayName}' 설치가 완료되었습니다.", ToastLength.Short)?.Show();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                _activeDownloads.Remove(descriptor.Id);
                RenderModelCards();
                Toast.MakeText(this, $"다운로드 실패 ({descriptor.DisplayName}): {ex.Message}", ToastLength.Long)?.Show();
            });
        }
    }

    private void StartSafImportFlow(ModelDescriptor descriptor)
    {
        _pendingSafImport = new PendingSafImportSession(descriptor);
        Toast.MakeText(
            this,
            $"주 모델 파일({descriptor.FileName})을 선택해 주세요.",
            ToastLength.Short)?.Show();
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

        // If the model requires companion files (e.g., SenseVoice tokens.txt), prompt sequentially.
        if (session.NextCompanionIndex < session.Descriptor.CompanionFiles.Count)
        {
            var nextCompanion = session.Descriptor.CompanionFiles[session.NextCompanionIndex];
            Toast.MakeText(
                this,
                $"보조 파일({nextCompanion.FileName})을 추가로 선택해 주세요.",
                ToastLength.Long)?.Show();
            LaunchSafDocumentPicker();
            return;
        }

        _pendingSafImport = null;
        _ = ExecuteSafImportAsync(session);
    }

    private async Task ExecuteSafImportAsync(PendingSafImportSession session)
    {
        var descriptor = session.Descriptor;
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
            await _host.ModelManager.ImportModelFromSafAsync(
                descriptor,
                session.PrimaryContentUri!,
                session.CompanionUris.Count > 0 ? session.CompanionUris : null,
                progress).ConfigureAwait(false);

            _installedModels = await _host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);
            await _host.TryAutoActivateInstalledModelsAsync().ConfigureAwait(false);

            RunOnUiThread(() =>
            {
                _activeDownloads.Remove(descriptor.Id);
                RefreshFreeStorageLabel();
                RenderModelCards();
                Toast.MakeText(this, $"'{descriptor.DisplayName}' SAF 임포트 완료!", ToastLength.Short)?.Show();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                _activeDownloads.Remove(descriptor.Id);
                RenderModelCards();
                Toast.MakeText(this, $"SAF 임포트 실패: {ex.Message}", ToastLength.Long)?.Show();
            });
        }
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
            var deleted = await _host.ModelManager.DeleteModelVersionAsync(record.ModelId, record.Version).ConfigureAwait(false);
            _installedModels = await _host.RefreshInstalledModelsSnapshotAsync().ConfigureAwait(false);
            RunOnUiThread(() =>
            {
                RefreshFreeStorageLabel();
                RenderModelCards();
                Toast.MakeText(
                    this,
                    deleted ? $"'{record.ModelId}' 삭제 완료" : "활성 모델은 삭제할 수 없습니다.",
                    ToastLength.Short)?.Show();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() => Toast.MakeText(this, $"모델 삭제 오류: {ex.Message}", ToastLength.Long)?.Show());
        }
    }

    private LinearLayout CreateCardContainer()
    {
        var card = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            Background = CreateRoundedBackground(Color.Rgb(22, 29, 39), Dp(16))
        };
        var pad = Dp(16);
        card.SetPadding(pad, pad, pad, pad);
        card.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = Dp(14)
        };
        return card;
    }

    private TextView CreateSectionHeader(string text)
        => CreateTextView(text, 16f, Color.White, bold: true);

    private TextView CreateTextView(string text, float sizeSp, Color color, bool bold = false)
    {
        var tv = new TextView(this) { Text = text };
        tv.SetTextSize(ComplexUnitType.Sp, sizeSp);
        tv.SetTextColor(color);
        if (bold)
        {
            tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        }

        return tv;
    }

    private TextView CreatePillBadge(string text, Color backgroundColor, Color textColor)
    {
        var badge = CreateTextView(text, 11.5f, textColor, bold: true);
        badge.SetPadding(Dp(10), Dp(4), Dp(10), Dp(4));
        badge.Background = CreateRoundedBackground(backgroundColor, Dp(999));
        return badge;
    }

    private void SetPillColor(TextView badge, Color backgroundColor, Color textColor)
    {
        badge.SetTextColor(textColor);
        badge.Background = CreateRoundedBackground(backgroundColor, Dp(999));
    }

    private Button CreateActionButton(string text, Color backgroundColor)
    {
        var btn = new Button(this)
        {
            Text = text
        };
        btn.SetAllCaps(false);
        btn.SetTextSize(ComplexUnitType.Sp, 13f);
        btn.SetTextColor(Color.White);
        btn.SetPadding(Dp(12), Dp(10), Dp(12), Dp(10));
        SetButtonColor(btn, backgroundColor);
        return btn;
    }

    private void SetButtonColor(Button button, Color backgroundColor)
        => button.Background = CreateRoundedBackground(backgroundColor, Dp(10));

    private static GradientDrawable CreateRoundedBackground(
        Color fillColor,
        int radiusPx,
        Color? strokeColor = null,
        int strokeWidthPx = 0)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(fillColor);
        drawable.SetCornerRadius(radiusPx);
        if (strokeColor.HasValue && strokeWidthPx > 0)
        {
            drawable.SetStroke(strokeWidthPx, strokeColor.Value);
        }

        return drawable;
    }

    private LinearLayout.LayoutParams WeightedButtonParams(int endMarginDp = 0)
        => new(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = Dp(endMarginDp)
        };

    private int Dp(int dp)
    {
        var density = Resources?.DisplayMetrics?.Density ?? 3f;
        return (int)Math.Round(dp * density);
    }

    private static string FormatBytes(long bytes)
    {
        const double gb = 1024d * 1024d * 1024d;
        const double mb = 1024d * 1024d;
        if (bytes >= gb)
        {
            return $"{bytes / gb:0.00} GB";
        }

        return $"{bytes / mb:0.0} MB";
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
