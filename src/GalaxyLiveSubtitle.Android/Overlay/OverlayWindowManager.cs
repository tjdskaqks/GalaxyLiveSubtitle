using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Widget;
using GalaxyLiveSubtitle.Android.Platform;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Overlay;

/// <summary>
/// Manages the floating live subtitle overlay via Android WindowManager.
/// Implements CHI/ASSETS/BBC/Netflix/WCAG-backed ergonomics:
/// - 4 WCAG 2.2 visual theme presets (including true-stroke CleanOutline)
/// - 9:16 short-form safe-zone positioning avoiding bottom chrome and right action button rails
/// - Romero-Ortells (2026) Korean-top / Original-top bilingual visual hierarchy
/// - BBC §21.5 anti-jitter left alignment during streaming translation and Roll-up
/// - Liu (CHI '23) 140ms fade-in / 320ms fade-out smoothing and 0.86 interim streaming opacity
/// - Ambient on-device privacy/listening cue and semantic Galaxy haptics.
/// </summary>
public sealed class OverlayWindowManager : ISubtitleDisplaySink, IDisposable
{
    private const long FadeInAnimationDurationMs = AndroidUiFactory.DurationFadeInMs;
    private const long FadeOutAnimationDurationMs = AndroidUiFactory.DurationFadeOutMs;
    private const long PrivacyCueDurationMs = 2500;
    private const float StreamingInterimAlpha = 0.86f;
    private const int MaxRollUpLines = 4;
    private const long DoubleTapTimeoutMs = 300;
    private const string DragPreviewPlaceholder = "실시간 번역 자막 미리보기";
    private const string PrivacyCueText = "기기 내 처리 중 · 외부 전송 없음";
    private const string TranslatingCueText = "번역 중…";

    private const WindowManagerFlags PassiveOverlayFlags =
        WindowManagerFlags.NotFocusable |
        WindowManagerFlags.NotTouchable |
        WindowManagerFlags.LayoutInScreen;

    private const WindowManagerFlags InteractiveOverlayFlags =
        WindowManagerFlags.NotFocusable |
        WindowManagerFlags.LayoutInScreen;

    private readonly Context _context;
    private readonly IWindowManager _windowManager;
    private readonly OverlayPreferencesStore _preferencesStore;
    private readonly Action<OverlayStyleSettings>? _onStylePersisted;
    private readonly Handler _mainHandler;
    private readonly Queue<string> _rollUpLines = new(MaxRollUpLines + 1);

    private OverlayStyleSettings _styleSettings;
    private OverlaySafeZoneLayout _currentSafeZone;
    private LinearLayout? _rootContainer;
    private GradientDrawable? _backgroundDrawable;
    private TextView? _dragHintView;
    private TextView? _ambientStatusView;
    private TextView? _bubbleLabelView;
    private OutlinedSubtitleTextView? _previewTextView;
    private OutlinedSubtitleTextView? _primaryTextView;
    private WindowManagerLayoutParams? _layoutParams;
    private OverlayTouchListener? _touchListener;

    private SubtitleState? _lastSubtitleState;
    private long _lastRollUpUtteranceId;
    private bool _isAttached;
    private bool _disposed;

    public OverlayWindowManager(
        Context context,
        OverlayPreferencesStore preferencesStore,
        OverlayStyleSettings initialStyle,
        Action<OverlayStyleSettings>? onStylePersisted = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(preferencesStore);
        ArgumentNullException.ThrowIfNull(initialStyle);

        _context = context.ApplicationContext ?? context;
        _windowManager = _context.GetSystemService(Context.WindowService).JavaCast<IWindowManager>()
            ?? throw new InvalidOperationException("Android WindowManager service is unavailable.");
        _preferencesStore = preferencesStore;
        _styleSettings = initialStyle;
        _onStylePersisted = onStylePersisted;
        _mainHandler = new Handler(Looper.MainLooper!);
        _currentSafeZone = ComputeSafeZone(initialStyle);
    }

    public void Attach()
    {
        RunOnMainThread(() =>
        {
            if (_disposed || _isAttached)
            {
                return;
            }

            BuildOverlayHierarchy();
            _windowManager.AddView(_rootContainer, _layoutParams);
            _isAttached = true;
            ApplyStyleInternal(_styleSettings, updateWindowLayout: false);
            ApplyInteractionModeInternal();
            ShowTransientPrivacyCue();
        });
    }

    public void Detach()
    {
        RunOnMainThread(() =>
        {
            if (!_isAttached || _rootContainer is null)
            {
                return;
            }

            try
            {
                _mainHandler.RemoveCallbacksAndMessages(null);
                _rootContainer.Animate()?.Cancel();
                _windowManager.RemoveViewImmediate(_rootContainer);
            }
            catch (Java.Lang.IllegalArgumentException)
            {
                // Already detached from WindowManager.
            }
            finally
            {
                _isAttached = false;
                _rootContainer.SetOnTouchListener(null);
                _touchListener?.Dispose();
                _touchListener = null;
                _rootContainer = null;
                _backgroundDrawable = null;
                _dragHintView = null;
                _ambientStatusView = null;
                _bubbleLabelView = null;
                _previewTextView = null;
                _primaryTextView = null;
                _layoutParams = null;
            }
        });
    }

    public void ApplyStyleSettings(OverlayStyleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        RunOnMainThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            var modeChanged = _styleSettings.IsDragEditMode != settings.IsDragEditMode ||
                              _styleSettings.IsMinimizedBubble != settings.IsMinimizedBubble ||
                              _styleSettings.IsRollUpMode != settings.IsRollUpMode ||
                              _styleSettings.DisplayMode != settings.DisplayMode ||
                              _styleSettings.BilingualOrder != settings.BilingualOrder;

            _styleSettings = settings;
            if (!_isAttached)
            {
                return;
            }

            ApplyStyleInternal(settings, updateWindowLayout: true);
            if (modeChanged)
            {
                SyncBilingualChildOrder();
                ApplyInteractionModeInternal();
                if (_lastSubtitleState is not null && !_styleSettings.IsMinimizedBubble)
                {
                    RenderSubtitleState(_lastSubtitleState);
                }
            }
        });
    }

    public void SetDragEditMode(bool enabled)
    {
        RunOnMainThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            _styleSettings = _styleSettings with { IsDragEditMode = enabled };
            if (!_isAttached)
            {
                return;
            }

            ApplyInteractionModeInternal();
            if (enabled)
            {
                AndroidUiFactory.PerformSemanticHaptic(_rootContainer, SemanticHapticType.ToggleOn);
            }
        });
    }

    public void OnSubtitleChanged(SubtitleState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        RunOnMainThread(() =>
        {
            if (_disposed || !_isAttached)
            {
                return;
            }

            _lastSubtitleState = state;
            UpdateRollUpHistory(state);

            if (_styleSettings.IsMinimizedBubble)
            {
                return;
            }

            RenderSubtitleState(state);
        });
    }

    public void OnConfigurationChanged()
    {
        RunOnMainThread(() =>
        {
            if (_disposed || !_isAttached)
            {
                return;
            }

            ApplyStyleInternal(_styleSettings, updateWindowLayout: true);
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
    }

    private void BuildOverlayHierarchy()
    {
        _currentSafeZone = ComputeSafeZone(_styleSettings);
        var padH = AndroidUiFactory.DpToPx(_context, 14);
        var padV = AndroidUiFactory.DpToPx(_context, 8);
        var theme = SubtitleThemePalette.Resolve(_styleSettings.ThemePreset, _styleSettings.BackgroundAlphaPercent);

        _backgroundDrawable = AndroidUiFactory.CreateRoundedBackground(
            AndroidUiFactory.FromArgbUInt(theme.BackgroundArgb),
            AndroidUiFactory.DpToPx(_context, 12));

        var initiallyVisible = _styleSettings.IsDragEditMode || _styleSettings.IsMinimizedBubble;
        _rootContainer = new LinearLayout(_context)
        {
            Orientation = Orientation.Vertical,
            Background = _backgroundDrawable,
            Visibility = initiallyVisible ? ViewStates.Visible : ViewStates.Gone,
            Alpha = initiallyVisible ? 1f : 0f
        };
        _rootContainer.SetGravity(GravityFlags.CenterHorizontal);
        _rootContainer.SetPadding(padH, padV, padH, padV);

        _dragHintView = AndroidUiFactory.CreateTextView(
            _context,
            BuildDragHintText(),
            11.5f,
            Color.Rgb(125, 211, 252));
        _dragHintView.Gravity = GravityFlags.Center;
        _dragHintView.Visibility = ViewStates.Gone;
        _dragHintView.SetPadding(0, 0, 0, AndroidUiFactory.DpToPx(_context, 4));

        _ambientStatusView = AndroidUiFactory.CreateTextView(
            _context,
            PrivacyCueText,
            10.5f,
            AndroidUiFactory.AccentCyan,
            bold: true);
        _ambientStatusView.Gravity = GravityFlags.Center;
        _ambientStatusView.Visibility = ViewStates.Gone;
        _ambientStatusView.SetPadding(0, 0, 0, AndroidUiFactory.DpToPx(_context, 2));
        AndroidUiFactory.ApplyLeadingIcon(_context, _ambientStatusView, Resource.Drawable.ic_lucide_shield_check, 13, AndroidUiFactory.AccentCyan, paddingDp: 5);

        _bubbleLabelView = AndroidUiFactory.CreateTextView(
            _context,
            "자막",
            13.5f,
            AndroidUiFactory.TextPrimary,
            bold: true);
        _bubbleLabelView.Gravity = GravityFlags.Center;
        _bubbleLabelView.SetMinimumHeight(AndroidUiFactory.DpToPx(_context, 36));
        _bubbleLabelView.Visibility = ViewStates.Gone;
        AndroidUiFactory.ApplyLeadingIcon(_context, _bubbleLabelView, Resource.Drawable.ic_lucide_captions, 16, AndroidUiFactory.TextPrimary, paddingDp: 6);

        _previewTextView = new OutlinedSubtitleTextView(_context)
        {
            Gravity = GravityFlags.Center,
            Visibility = ViewStates.Gone
        };
        _previewTextView.SetMaxWidth(_currentSafeZone.MaxTextWidthPx);
        _previewTextView.SetTextSize(ComplexUnitType.Sp, _styleSettings.PreviewFontSizeSp);
        _previewTextView.SetLineSpacing(0f, 1.30f);
        _previewTextView.SetPadding(0, AndroidUiFactory.DpToPx(_context, 1), 0, AndroidUiFactory.DpToPx(_context, 1));

        _primaryTextView = new OutlinedSubtitleTextView(_context)
        {
            Gravity = GravityFlags.Center,
            Visibility = ViewStates.Gone
        };
        _primaryTextView.SetMaxWidth(_currentSafeZone.MaxTextWidthPx);
        _primaryTextView.SetTextSize(ComplexUnitType.Sp, _styleSettings.FontSizeSp);
        _primaryTextView.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        _primaryTextView.SetLineSpacing(0f, 1.32f);

        _rootContainer.AddView(_dragHintView);
        _rootContainer.AddView(_ambientStatusView);
        _rootContainer.AddView(_bubbleLabelView);
        SyncBilingualChildOrder();

        _layoutParams = new WindowManagerLayoutParams(
            ViewGroup.LayoutParams.WrapContent,
            ViewGroup.LayoutParams.WrapContent,
            WindowManagerTypes.ApplicationOverlay,
            PassiveOverlayFlags,
            Format.Translucent)
        {
            Gravity = (_currentSafeZone.AnchorTop ? GravityFlags.Top : GravityFlags.Bottom) | GravityFlags.CenterHorizontal,
            X = _currentSafeZone.OffsetX,
            Y = _currentSafeZone.OffsetY
        };
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            _layoutParams.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
        }

        _touchListener = new OverlayTouchListener(this);
        _rootContainer.SetOnTouchListener(_touchListener);
    }

    /// <summary>
    /// Orders primary Korean (L1) and original source (L2) views per Romero-Ortells et al. (2026):
    /// KoreanTop (default) maximizes comprehension via top-line dominance; OriginalTop supports language shadowing.
    /// </summary>
    private void SyncBilingualChildOrder()
    {
        if (_rootContainer is null || _primaryTextView is null || _previewTextView is null)
        {
            return;
        }

        _rootContainer.RemoveView(_primaryTextView);
        _rootContainer.RemoveView(_previewTextView);

        if (_styleSettings.BilingualOrder == BilingualLineOrder.KoreanTop)
        {
            _rootContainer.AddView(_primaryTextView);
            _rootContainer.AddView(_previewTextView);
        }
        else
        {
            _rootContainer.AddView(_previewTextView);
            _rootContainer.AddView(_primaryTextView);
        }
    }

    public void ShowTransientStatusBanner(string message, long durationMs = 3500)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        RunOnMainThread(() =>
        {
            if (_disposed || !_isAttached || _rootContainer is null || _ambientStatusView is null || _styleSettings.IsMinimizedBubble)
            {
                return;
            }

            AndroidUiFactory.ApplyLeadingIcon(_context, _ambientStatusView, Resource.Drawable.ic_lucide_shield_check, 13, AndroidUiFactory.AccentCyan, paddingDp: 5);
            _ambientStatusView.Text = message;
            _ambientStatusView.Visibility = ViewStates.Visible;
            FadeInContainerIfHidden();

            _mainHandler.PostDelayed(() =>
            {
                if (_disposed || !_isAttached || _ambientStatusView is null || _rootContainer is null)
                {
                    return;
                }

                if (_ambientStatusView.Text == message)
                {
                    _ambientStatusView.Visibility = ViewStates.Gone;
                    var hasSubtitle = !string.IsNullOrWhiteSpace(_primaryTextView?.Text) ||
                                      !string.IsNullOrWhiteSpace(_previewTextView?.Text);
                    if (!hasSubtitle && !_styleSettings.IsDragEditMode && !_styleSettings.IsMinimizedBubble)
                    {
                        FadeOutContainer();
                    }
                }
            }, Math.Max(800, durationMs));
        });
    }

    private void ShowTransientPrivacyCue() => ShowTransientStatusBanner(PrivacyCueText, PrivacyCueDurationMs);

    private void UpdateRollUpHistory(SubtitleState state)
    {
        if (state.Stage == SubtitleStage.Cleared)
        {
            _rollUpLines.Clear();
            _lastRollUpUtteranceId = 0;
            return;
        }

        if (state.Stage is SubtitleStage.FinalKorean or SubtitleStage.Translated &&
            !string.IsNullOrWhiteSpace(state.PrimaryKoreanText) &&
            state.UtteranceId != _lastRollUpUtteranceId)
        {
            _lastRollUpUtteranceId = state.UtteranceId;
            _rollUpLines.Enqueue(state.PrimaryKoreanText.Trim());
            while (_rollUpLines.Count > MaxRollUpLines)
            {
                _rollUpLines.Dequeue();
            }
        }
    }

    private void RenderSubtitleState(SubtitleState state)
    {
        if (_rootContainer is null || _previewTextView is null || _primaryTextView is null || _ambientStatusView is null)
        {
            return;
        }

        var showPreviewLine = _styleSettings.DisplayMode == SubtitleDisplayMode.Bilingual;

        switch (state.Stage)
        {
            case SubtitleStage.Cleared:
                _rootContainer.Animate()?.Cancel();
                _ambientStatusView.Visibility = ViewStates.Gone;
                _previewTextView.Text = string.Empty;
                _previewTextView.Visibility = ViewStates.Gone;
                _primaryTextView.Text = string.Empty;
                _primaryTextView.Visibility = ViewStates.Gone;
                if (!_styleSettings.IsDragEditMode)
                {
                    _rootContainer.Alpha = 0f;
                    _rootContainer.Visibility = ViewStates.Gone;
                }
                break;

            case SubtitleStage.FadedOut:
                _ambientStatusView.Visibility = ViewStates.Gone;
                if (!_styleSettings.IsDragEditMode)
                {
                    FadeOutContainer();
                }
                break;

            case SubtitleStage.PreviewOriginal:
                AndroidUiFactory.ApplyLeadingIcon(_context, _ambientStatusView, Resource.Drawable.ic_lucide_sparkles, 13, AndroidUiFactory.AccentCyan, paddingDp: 5);
                if (!showPreviewLine)
                {
                    _previewTextView.Text = string.Empty;
                    _previewTextView.Visibility = ViewStates.Gone;
                    _ambientStatusView.Text = TranslatingCueText;
                    _ambientStatusView.Visibility = ViewStates.Visible;
                    FadeInContainerIfHidden();
                    break;
                }

                FadeInContainerIfHidden();
                _ambientStatusView.Text = TranslatingCueText;
                _ambientStatusView.Visibility = ViewStates.Visible;
                _previewTextView.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
                _previewTextView.Text = state.PreviewSourceText ?? string.Empty;
                _previewTextView.Visibility = string.IsNullOrWhiteSpace(state.PreviewSourceText)
                    ? ViewStates.Gone
                    : ViewStates.Visible;
                if (!_styleSettings.IsRollUpMode)
                {
                    _primaryTextView.Text = string.Empty;
                    _primaryTextView.Visibility = ViewStates.Gone;
                }
                break;

            case SubtitleStage.FinalKorean:
            case SubtitleStage.StreamingTranslation:
            case SubtitleStage.Translated:
                FadeInContainerIfHidden();
                var isStreaming = state.Stage == SubtitleStage.StreamingTranslation;
                _ambientStatusView.Visibility = ViewStates.Gone;

                if (!showPreviewLine || string.IsNullOrWhiteSpace(state.PreviewSourceText))
                {
                    _previewTextView.Text = string.Empty;
                    _previewTextView.Visibility = ViewStates.Gone;
                }
                else
                {
                    _previewTextView.Gravity = (isStreaming || _styleSettings.IsRollUpMode)
                        ? GravityFlags.Start | GravityFlags.CenterVertical
                        : GravityFlags.Center;
                    _previewTextView.Text = state.PreviewSourceText;
                    _previewTextView.Visibility = ViewStates.Visible;
                }

                var primaryText = BuildPrimaryDisplayText(state);
                // BBC §21.5: Left-align during live incremental streaming and Roll-up to prevent horizontal jitter.
                _primaryTextView.Gravity = (isStreaming || _styleSettings.IsRollUpMode)
                    ? GravityFlags.Start | GravityFlags.CenterVertical
                    : GravityFlags.Center;
                // Minimal interim vs finalized cue (Berke ASSETS '17) + Emil Frequency Rule:
                // zero animation on per-token updates, smooth 140ms ease-out settle only when finalized.
                _primaryTextView.Animate()?.Cancel();
                if (isStreaming)
                {
                    _primaryTextView.Alpha = StreamingInterimAlpha;
                }
                else if (_primaryTextView.Alpha < 0.99f && !AndroidUiFactory.IsReducedMotionEnabled(_context))
                {
                    _primaryTextView.Animate()!
                        .Alpha(1.0f)!
                        .SetDuration(FadeInAnimationDurationMs)!
                        .SetInterpolator(AndroidUiFactory.CreateEaseOutInterpolator())!
                        .Start();
                }
                else
                {
                    _primaryTextView.Alpha = 1.0f;
                }
                _primaryTextView.Text = primaryText;
                _primaryTextView.Visibility = string.IsNullOrWhiteSpace(primaryText)
                    ? ViewStates.Gone
                    : ViewStates.Visible;
                break;
        }
    }

    private void FadeInContainerIfHidden()
    {
        if (_rootContainer is null)
        {
            return;
        }

        _rootContainer.Animate()?.Cancel();
        if (AndroidUiFactory.IsReducedMotionEnabled(_context))
        {
            _rootContainer.Alpha = 1f;
            _rootContainer.ScaleX = 1f;
            _rootContainer.ScaleY = 1f;
            _rootContainer.TranslationY = 0f;
            _rootContainer.Visibility = ViewStates.Visible;
            return;
        }

        if (_rootContainer.Visibility != ViewStates.Visible)
        {
            _rootContainer.Alpha = 0f;
            _rootContainer.ScaleX = AndroidUiFactory.DefaultPressScale;
            _rootContainer.ScaleY = AndroidUiFactory.DefaultPressScale;
            _rootContainer.TranslationY = AndroidUiFactory.DpToPx(_context, 4);
            _rootContainer.Visibility = ViewStates.Visible;
        }

        // Interruptible retarget: smoothly animate from current Alpha/Scale/TranslationY to resting state.
        if (_rootContainer.Alpha < 0.99f || _rootContainer.ScaleX < 0.999f || MathF.Abs(_rootContainer.TranslationY) > 0.5f)
        {
            _rootContainer.Animate()!
                .Alpha(1f)!
                .ScaleX(1f)!
                .ScaleY(1f)!
                .TranslationY(0f)!
                .SetDuration(FadeInAnimationDurationMs)!
                .SetInterpolator(AndroidUiFactory.CreateEaseOutInterpolator())!
                .Start();
        }
    }

    private void FadeOutContainer()
    {
        if (_rootContainer is null)
        {
            return;
        }

        _rootContainer.Animate()?.Cancel();
        if (AndroidUiFactory.IsReducedMotionEnabled(_context))
        {
            _rootContainer.Alpha = 0f;
            _rootContainer.Visibility = ViewStates.Gone;
            return;
        }

        _rootContainer.Animate()!
            .Alpha(0f)!
            .SetDuration(FadeOutAnimationDurationMs)!
            .SetInterpolator(AndroidUiFactory.CreateEaseOutInterpolator())!
            .WithEndAction(new Java.Lang.Runnable(() =>
            {
                if (_rootContainer is not null && _rootContainer.Alpha <= 0.02f && !_styleSettings.IsDragEditMode && !_styleSettings.IsMinimizedBubble)
                {
                    _rootContainer.Visibility = ViewStates.Gone;
                }
            }))!
            .Start();
    }

    private string BuildPrimaryDisplayText(SubtitleState state)
    {
        if (!_styleSettings.IsRollUpMode)
        {
            return state.PrimaryKoreanText ?? string.Empty;
        }

        if (state.Stage == SubtitleStage.StreamingTranslation && !string.IsNullOrWhiteSpace(state.PrimaryKoreanText))
        {
            var trailing = _rollUpLines.TakeLast(MaxRollUpLines - 1).ToList();
            trailing.Add(state.PrimaryKoreanText.Trim());
            return string.Join("\n", trailing);
        }

        if (_rollUpLines.Count > 0)
        {
            return string.Join("\n", _rollUpLines);
        }

        return state.PrimaryKoreanText ?? string.Empty;
    }

    private void ApplyStyleInternal(OverlayStyleSettings settings, bool updateWindowLayout)
    {
        _currentSafeZone = ComputeSafeZone(settings);
        var theme = SubtitleThemePalette.Resolve(settings.ThemePreset, settings.BackgroundAlphaPercent);

        if (_backgroundDrawable is not null && !settings.IsMinimizedBubble)
        {
            _backgroundDrawable.SetColor(AndroidUiFactory.FromArgbUInt(theme.BackgroundArgb));
            _backgroundDrawable.SetCornerRadius(AndroidUiFactory.DpToPx(_context, 12));
        }

        var outlinePx = theme.UsesOutline ? AndroidUiFactory.DpToPx(_context, theme.OutlineWidthDp) : 0f;
        var outlineColor = AndroidUiFactory.FromArgbUInt(theme.OutlineStrokeArgb);

        if (_previewTextView is not null)
        {
            _previewTextView.SetMaxWidth(_currentSafeZone.MaxTextWidthPx);
            _previewTextView.SetTextSize(ComplexUnitType.Sp, settings.PreviewFontSizeSp);
            _previewTextView.SetTextColor(AndroidUiFactory.FromArgbUInt(theme.SecondaryTextArgb));
            _previewTextView.ConfigureOutline(outlinePx * 0.85f, outlineColor);
            _previewTextView.SetShadowLayer(theme.UsesOutline ? 4f : 2.5f, 0f, 1.5f, Color.Argb(210, 0, 0, 0));
        }

        if (_primaryTextView is not null)
        {
            _primaryTextView.SetMaxWidth(_currentSafeZone.MaxTextWidthPx);
            _primaryTextView.SetTextSize(ComplexUnitType.Sp, settings.FontSizeSp);
            _primaryTextView.SetTextColor(AndroidUiFactory.FromArgbUInt(theme.PrimaryTextArgb));
            _primaryTextView.ConfigureOutline(outlinePx, outlineColor);
            _primaryTextView.SetShadowLayer(theme.UsesOutline ? 5f : 3.5f, 0f, 2f, Color.Argb(230, 0, 0, 0));
        }

        if (_layoutParams is not null)
        {
            _layoutParams.Gravity = (_currentSafeZone.AnchorTop ? GravityFlags.Top : GravityFlags.Bottom) | GravityFlags.CenterHorizontal;
            _layoutParams.X = _currentSafeZone.OffsetX;
            _layoutParams.Y = _currentSafeZone.OffsetY;
            if (updateWindowLayout && _isAttached && _rootContainer is not null)
            {
                _windowManager.UpdateViewLayout(_rootContainer, _layoutParams);
            }
        }
    }

    private void ApplyInteractionModeInternal()
    {
        if (!_isAttached ||
            _rootContainer is null ||
            _layoutParams is null ||
            _backgroundDrawable is null ||
            _dragHintView is null ||
            _bubbleLabelView is null)
        {
            return;
        }

        if (_styleSettings.IsMinimizedBubble)
        {
            _rootContainer.Animate()?.Cancel();
            _layoutParams.Flags = InteractiveOverlayFlags;
            _backgroundDrawable.SetColor(Color.Argb(235, 14, 116, 144));
            _backgroundDrawable.SetCornerRadius(AndroidUiFactory.DpToPx(_context, 999));
            _backgroundDrawable.SetStroke(AndroidUiFactory.DpToPx(_context, 1.5f), Color.Rgb(125, 211, 252));
            _rootContainer.SetPadding(
                AndroidUiFactory.DpToPx(_context, 18),
                AndroidUiFactory.DpToPx(_context, 8),
                AndroidUiFactory.DpToPx(_context, 18),
                AndroidUiFactory.DpToPx(_context, 8));

            _dragHintView.Visibility = ViewStates.Gone;
            if (_ambientStatusView is not null) _ambientStatusView.Visibility = ViewStates.Gone;
            if (_previewTextView is not null) _previewTextView.Visibility = ViewStates.Gone;
            if (_primaryTextView is not null) _primaryTextView.Visibility = ViewStates.Gone;

            _bubbleLabelView.Visibility = ViewStates.Visible;
            _rootContainer.Alpha = 1f;
            _rootContainer.Visibility = ViewStates.Visible;
            _windowManager.UpdateViewLayout(_rootContainer, _layoutParams);
            return;
        }

        // Restore regular subtitle card padding and appearance.
        var theme = SubtitleThemePalette.Resolve(_styleSettings.ThemePreset, _styleSettings.BackgroundAlphaPercent);
        _bubbleLabelView.Visibility = ViewStates.Gone;
        _rootContainer.SetPadding(
            AndroidUiFactory.DpToPx(_context, 14),
            AndroidUiFactory.DpToPx(_context, 8),
            AndroidUiFactory.DpToPx(_context, 14),
            AndroidUiFactory.DpToPx(_context, 8));
        _backgroundDrawable.SetColor(AndroidUiFactory.FromArgbUInt(theme.BackgroundArgb));
        _backgroundDrawable.SetCornerRadius(AndroidUiFactory.DpToPx(_context, 12));

        var dragEnabled = _styleSettings.IsDragEditMode;
        _layoutParams.Flags = dragEnabled ? InteractiveOverlayFlags : PassiveOverlayFlags;

        if (dragEnabled)
        {
            _rootContainer.Animate()?.Cancel();
            _backgroundDrawable.SetStroke(AndroidUiFactory.DpToPx(_context, 2), Color.Rgb(56, 189, 248));
            _dragHintView.Text = BuildDragHintText();
            _dragHintView.Visibility = ViewStates.Visible;
            _rootContainer.Alpha = 1f;
            _rootContainer.Visibility = ViewStates.Visible;

            if (_primaryTextView is not null && string.IsNullOrWhiteSpace(_primaryTextView.Text))
            {
                _primaryTextView.Alpha = 1f;
                _primaryTextView.Text = DragPreviewPlaceholder;
                _primaryTextView.Visibility = ViewStates.Visible;
            }
        }
        else
        {
            if (!theme.UsesOutline && theme.EffectiveAlphaPercent > 0)
            {
                _backgroundDrawable.SetStroke(Math.Max(1, AndroidUiFactory.DpToPx(_context, 1)), AndroidUiFactory.BorderHairline);
            }
            else
            {
                _backgroundDrawable.SetStroke(0, Color.Transparent);
            }
            _dragHintView.Visibility = ViewStates.Gone;

            var hasSubtitle = !string.IsNullOrWhiteSpace(_previewTextView?.Text) ||
                              !string.IsNullOrWhiteSpace(_primaryTextView?.Text);
            if (_primaryTextView?.Text == DragPreviewPlaceholder && string.IsNullOrWhiteSpace(_previewTextView?.Text))
            {
                _primaryTextView.Text = string.Empty;
                _primaryTextView.Visibility = ViewStates.Gone;
                hasSubtitle = false;
            }

            if (!hasSubtitle)
            {
                _rootContainer.Alpha = 0f;
                _rootContainer.Visibility = ViewStates.Gone;
            }
        }

        _windowManager.UpdateViewLayout(_rootContainer, _layoutParams);
    }

    private (int Width, int Height, int StatusBarPx, int NavBarPx, bool IsLandscape) GetCurrentDisplayMetrics()
    {
        var dm = _context.Resources?.DisplayMetrics;
        var width = dm?.WidthPixels ?? 1080;
        var height = dm?.HeightPixels ?? 2340;
        var statusBarPx = ResolveSystemBarHeightPx("status_bar_height", fallbackDp: 28);
        var navBarPx = ResolveSystemBarHeightPx("navigation_bar_height", fallbackDp: 40);

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            try
            {
                var metrics = _windowManager.CurrentWindowMetrics;
                var bounds = metrics.Bounds;
                if (bounds.Width() > 0 && bounds.Height() > 0)
                {
                    width = bounds.Width();
                    height = bounds.Height();
                }

                var insets = metrics.WindowInsets.GetInsets(
                    WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
                statusBarPx = Math.Max(statusBarPx, insets.Top);
                navBarPx = Math.Max(navBarPx, insets.Bottom);
            }
            catch
            {
                // Fall back to DisplayMetrics + dimen resource estimates.
            }
        }

        return (width, height, statusBarPx, navBarPx, width > height);
    }

    private OverlaySafeZoneLayout ComputeSafeZone(OverlayStyleSettings settings)
    {
        var display = GetCurrentDisplayMetrics();
        return OverlaySafeZoneCalculator.CalculateLayout(
            screenWidthPx: display.Width,
            screenHeightPx: display.Height,
            statusBarPx: display.StatusBarPx,
            navBarPx: display.NavBarPx,
            preset: settings.PositionPreset,
            customOffsetX: settings.OffsetX,
            customOffsetY: settings.OffsetY,
            customLandscapeOffsetX: settings.LandscapeOffsetX,
            customLandscapeOffsetY: settings.LandscapeOffsetY,
            hasCustomLandscapePosition: settings.HasCustomLandscapePosition);
    }

    private void RefreshSafeZoneForDrag()
    {
        _currentSafeZone = ComputeSafeZone(_styleSettings);
    }

    private int ResolveSystemBarHeightPx(string resourceName, float fallbackDp)
    {
        try
        {
            var res = _context.Resources;
            if (res is not null)
            {
                var id = res.GetIdentifier(resourceName, "dimen", "android");
                if (id > 0)
                {
                    return res.GetDimensionPixelSize(id);
                }
            }
        }
        catch
        {
            // Ignore platform resource lookup edge cases.
        }

        return AndroidUiFactory.DpToPx(_context, fallbackDp);
    }

    private string BuildDragHintText()
    {
        var viewMode = _styleSettings.IsRollUpMode ? "Roll-up 4줄" : "2줄 카드";
        return $"드래그 이동 · 더블탭 보기 전환 ({viewMode})";
    }

    private void UpdateDragOffset(int nextX, int nextY)
    {
        if (!_isAttached || _rootContainer is null || _layoutParams is null)
        {
            return;
        }

        var display = GetCurrentDisplayMetrics();
        var (clampedX, clampedY) = OverlaySafeZoneCalculator.ClampDragPosition(
            nextX,
            nextY,
            display.Width,
            _rootContainer.Width,
            _currentSafeZone);

        // Switch anchor to Bottom when user drags freely so Y coordinates stay consistent with saved offsets
        _layoutParams.Gravity = GravityFlags.Bottom | GravityFlags.CenterHorizontal;
        _layoutParams.X = clampedX;
        _layoutParams.Y = clampedY;
        _windowManager.UpdateViewLayout(_rootContainer, _layoutParams);
    }

    private void CommitDragOffset()
    {
        if (_layoutParams is null)
        {
            return;
        }

        AndroidUiFactory.PerformSemanticHaptic(_rootContainer, SemanticHapticType.Confirm);
        var display = GetCurrentDisplayMetrics();
        var updated = display.IsLandscape
            ? _styleSettings with
            {
                PositionPreset = OverlayPositionPreset.Custom,
                LandscapeOffsetX = _layoutParams.X,
                LandscapeOffsetY = _layoutParams.Y,
                HasCustomLandscapePosition = true
            }
            : _styleSettings with
            {
                PositionPreset = OverlayPositionPreset.Custom,
                OffsetX = _layoutParams.X,
                OffsetY = _layoutParams.Y
            };

        PersistAndNotify(updated);
    }

    private void OnBubbleTapped()
    {
        AndroidUiFactory.PerformSemanticHaptic(_rootContainer, SemanticHapticType.ToggleOn);
        var restored = _styleSettings with { IsMinimizedBubble = false };
        PersistAndNotify(restored);
        ApplyInteractionModeInternal();
        if (_lastSubtitleState is not null)
        {
            RenderSubtitleState(_lastSubtitleState);
        }
    }

    private void OnDragModeDoubleTapped()
    {
        var nextRollUp = !_styleSettings.IsRollUpMode;
        AndroidUiFactory.PerformSemanticHaptic(_rootContainer, nextRollUp ? SemanticHapticType.ToggleOn : SemanticHapticType.ToggleOff);
        var toggled = _styleSettings with { IsRollUpMode = nextRollUp };
        PersistAndNotify(toggled);
        if (_dragHintView is not null)
        {
            _dragHintView.Text = BuildDragHintText();
        }

        if (_lastSubtitleState is not null)
        {
            RenderSubtitleState(_lastSubtitleState);
        }
    }

    private void PersistAndNotify(OverlayStyleSettings updated)
    {
        _styleSettings = updated;
        _preferencesStore.SaveStyleSettings(updated);
        _onStylePersisted?.Invoke(updated);
    }

    private void RunOnMainThread(Action action)
    {
        if (Looper.MyLooper() == Looper.MainLooper)
        {
            action();
        }
        else
        {
            _mainHandler.Post(action);
        }
    }

    private sealed class OverlayTouchListener : Java.Lang.Object, View.IOnTouchListener
    {
        private readonly WeakReference<OverlayWindowManager>? _ownerRef;
        private readonly float _tapSlopPx;
        private float _downRawX;
        private float _downRawY;
        private int _initialX;
        private int _initialY;
        private bool _moved;
        private long _lastTapTimeMs;

        public OverlayTouchListener(OverlayWindowManager owner)
            : base()
        {
            _ownerRef = new WeakReference<OverlayWindowManager>(owner);
            _tapSlopPx = AndroidUiFactory.DpToPx(owner._context, 10);
        }

        public OverlayTouchListener()
            : base()
        {
        }

        public OverlayTouchListener(IntPtr javaReference, JniHandleOwnership transfer)
            : base(javaReference, transfer)
        {
        }

        public bool OnTouch(View? v, MotionEvent? e)
        {
            if (_ownerRef is null || !_ownerRef.TryGetTarget(out var owner) || e is null || owner._layoutParams is null)
            {
                return false;
            }

            var isInteractive = owner._styleSettings.IsDragEditMode || owner._styleSettings.IsMinimizedBubble;
            if (!isInteractive)
            {
                return false;
            }

            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    owner.RefreshSafeZoneForDrag();
                    _downRawX = e.RawX;
                    _downRawY = e.RawY;
                    _initialX = owner._layoutParams.X;
                    if (owner._layoutParams.Gravity.HasFlag(GravityFlags.Top))
                    {
                        var display = owner.GetCurrentDisplayMetrics();
                        var viewHeight = Math.Max(100, owner._rootContainer?.Height ?? 140);
                        _initialY = Math.Clamp(
                            display.Height - owner._layoutParams.Y - viewHeight,
                            owner._currentSafeZone.MinDragYPx,
                            owner._currentSafeZone.MaxDragYPx);
                    }
                    else
                    {
                        _initialY = owner._layoutParams.Y;
                    }
                    _moved = false;
                    return true;

                case MotionEventActions.Move:
                    var dx = e.RawX - _downRawX;
                    var dy = _downRawY - e.RawY;
                    if (!_moved && (MathF.Abs(dx) > _tapSlopPx || MathF.Abs(dy) > _tapSlopPx))
                    {
                        _moved = true;
                        AndroidUiFactory.PerformSemanticHaptic(v, SemanticHapticType.SegmentTick);
                    }

                    if (_moved)
                    {
                        owner.UpdateDragOffset(_initialX + (int)Math.Round(dx), _initialY + (int)Math.Round(dy));
                    }

                    return true;

                case MotionEventActions.Up:
                    if (_moved)
                    {
                        owner.CommitDragOffset();
                        return true;
                    }

                    if (owner._styleSettings.IsMinimizedBubble)
                    {
                        owner.OnBubbleTapped();
                        return true;
                    }

                    var now = SystemClock.UptimeMillis();
                    if (now - _lastTapTimeMs <= DoubleTapTimeoutMs)
                    {
                        _lastTapTimeMs = 0;
                        owner.OnDragModeDoubleTapped();
                    }
                    else
                    {
                        _lastTapTimeMs = now;
                    }

                    return true;

                case MotionEventActions.Cancel:
                    if (_moved)
                    {
                        owner.CommitDragOffset();
                    }

                    return true;

                default:
                    return false;
            }
        }
    }
}
