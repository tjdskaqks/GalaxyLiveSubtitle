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
/// Supports touch pass-through by default, drag-edit mode, double-tap Roll-up toggle (max 4 lines),
/// bilingual/translated-only/original-only display modes, and a collapsible minimized pill bubble.
/// </summary>
public sealed class OverlayWindowManager : ISubtitleDisplaySink, IDisposable
{
    private const long FadeOutAnimationDurationMs = 350;
    private const int MaxRollUpLines = 4;
    private const long DoubleTapTimeoutMs = 300;
    private const string DragPreviewPlaceholder = "실시간 번역 자막 미리보기";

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
    private LinearLayout? _rootContainer;
    private GradientDrawable? _backgroundDrawable;
    private TextView? _dragHintView;
    private TextView? _bubbleLabelView;
    private TextView? _previewTextView;
    private TextView? _primaryTextView;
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
                              _styleSettings.DisplayMode != settings.DisplayMode;

            _styleSettings = settings;
            if (!_isAttached)
            {
                return;
            }

            ApplyStyleInternal(settings, updateWindowLayout: true);
            if (modeChanged)
            {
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
        var padH = AndroidUiFactory.DpToPx(_context, 16);
        var padV = AndroidUiFactory.DpToPx(_context, 10);
        var maxWidthPx = (int)((_context.Resources?.DisplayMetrics?.WidthPixels ?? 1080) * 0.90f);

        _backgroundDrawable = AndroidUiFactory.CreateRoundedBackground(
            Color.Argb(_styleSettings.GetBackgroundAlphaByte(), 16, 18, 22),
            AndroidUiFactory.DpToPx(_context, 14));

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

        _bubbleLabelView = AndroidUiFactory.CreateTextView(
            _context,
            "자막",
            13.5f,
            Color.Rgb(224, 242, 254),
            bold: true);
        _bubbleLabelView.Gravity = GravityFlags.Center;
        _bubbleLabelView.Visibility = ViewStates.Gone;

        _previewTextView = new TextView(_context)
        {
            Gravity = GravityFlags.Center,
            Visibility = ViewStates.Gone
        };
        _previewTextView.SetMaxWidth(maxWidthPx);
        _previewTextView.SetTextSize(ComplexUnitType.Sp, _styleSettings.PreviewFontSizeSp);
        _previewTextView.SetTextColor(Color.Argb(215, 226, 232, 240));
        _previewTextView.SetShadowLayer(3f, 0f, 1.5f, Color.Argb(200, 0, 0, 0));
        _previewTextView.SetPadding(0, 0, 0, AndroidUiFactory.DpToPx(_context, 2));

        _primaryTextView = new TextView(_context)
        {
            Gravity = GravityFlags.Center,
            Visibility = ViewStates.Gone
        };
        _primaryTextView.SetMaxWidth(maxWidthPx);
        _primaryTextView.SetTextSize(ComplexUnitType.Sp, _styleSettings.FontSizeSp);
        _primaryTextView.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        _primaryTextView.SetTextColor(Color.White);
        _primaryTextView.SetShadowLayer(4f, 0f, 2f, Color.Argb(230, 0, 0, 0));

        _rootContainer.AddView(_dragHintView);
        _rootContainer.AddView(_bubbleLabelView);
        _rootContainer.AddView(_previewTextView);
        _rootContainer.AddView(_primaryTextView);

        _layoutParams = new WindowManagerLayoutParams(
            ViewGroup.LayoutParams.WrapContent,
            ViewGroup.LayoutParams.WrapContent,
            WindowManagerTypes.ApplicationOverlay,
            PassiveOverlayFlags,
            Format.Translucent)
        {
            Gravity = GravityFlags.Bottom | GravityFlags.CenterHorizontal,
            X = _styleSettings.OffsetX,
            Y = _styleSettings.OffsetY
        };

        _touchListener = new OverlayTouchListener(this);
        _rootContainer.SetOnTouchListener(_touchListener);
    }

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
        if (_rootContainer is null || _previewTextView is null || _primaryTextView is null)
        {
            return;
        }

        var showPreviewLine = _styleSettings.DisplayMode == SubtitleDisplayMode.Bilingual;

        switch (state.Stage)
        {
            case SubtitleStage.Cleared:
                _rootContainer.Animate()?.Cancel();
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
                if (!_styleSettings.IsDragEditMode)
                {
                    _rootContainer.Animate()!
                        .Alpha(0f)!
                        .SetDuration(FadeOutAnimationDurationMs)!
                        .Start();
                }
                break;

            case SubtitleStage.PreviewOriginal:
                if (!showPreviewLine)
                {
                    // TranslatedOnly hides source preview to minimize screen occlusion.
                    _previewTextView.Text = string.Empty;
                    _previewTextView.Visibility = ViewStates.Gone;
                    break;
                }

                _rootContainer.Animate()?.Cancel();
                _rootContainer.Alpha = 1f;
                _rootContainer.Visibility = ViewStates.Visible;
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
                _rootContainer.Animate()?.Cancel();
                _rootContainer.Alpha = 1f;
                _rootContainer.Visibility = ViewStates.Visible;

                if (!showPreviewLine || string.IsNullOrWhiteSpace(state.PreviewSourceText))
                {
                    _previewTextView.Text = string.Empty;
                    _previewTextView.Visibility = ViewStates.Gone;
                }
                else
                {
                    _previewTextView.Text = state.PreviewSourceText;
                    _previewTextView.Visibility = ViewStates.Visible;
                }

                var primaryText = BuildPrimaryDisplayText(state);
                _primaryTextView.Gravity = _styleSettings.IsRollUpMode
                    ? GravityFlags.Start | GravityFlags.CenterVertical
                    : GravityFlags.Center;
                _primaryTextView.Text = primaryText;
                _primaryTextView.Visibility = string.IsNullOrWhiteSpace(primaryText)
                    ? ViewStates.Gone
                    : ViewStates.Visible;
                break;
        }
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
        if (_backgroundDrawable is not null && !settings.IsMinimizedBubble)
        {
            _backgroundDrawable.SetColor(Color.Argb(settings.GetBackgroundAlphaByte(), 16, 18, 22));
            _backgroundDrawable.SetCornerRadius(AndroidUiFactory.DpToPx(_context, 14));
        }

        _previewTextView?.SetTextSize(ComplexUnitType.Sp, settings.PreviewFontSizeSp);
        _primaryTextView?.SetTextSize(ComplexUnitType.Sp, settings.FontSizeSp);

        if (_layoutParams is not null)
        {
            _layoutParams.X = settings.OffsetX;
            _layoutParams.Y = settings.OffsetY;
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
            _backgroundDrawable.SetColor(Color.Argb(230, 14, 116, 144));
            _backgroundDrawable.SetCornerRadius(AndroidUiFactory.DpToPx(_context, 999));
            _backgroundDrawable.SetStroke(AndroidUiFactory.DpToPx(_context, 1.5f), Color.Rgb(125, 211, 252));
            _rootContainer.SetPadding(
                AndroidUiFactory.DpToPx(_context, 16),
                AndroidUiFactory.DpToPx(_context, 8),
                AndroidUiFactory.DpToPx(_context, 16),
                AndroidUiFactory.DpToPx(_context, 8));

            _dragHintView.Visibility = ViewStates.Gone;
            if (_previewTextView is not null)
            {
                _previewTextView.Visibility = ViewStates.Gone;
            }

            if (_primaryTextView is not null)
            {
                _primaryTextView.Visibility = ViewStates.Gone;
            }

            _bubbleLabelView.Visibility = ViewStates.Visible;
            _rootContainer.Alpha = 1f;
            _rootContainer.Visibility = ViewStates.Visible;
            _windowManager.UpdateViewLayout(_rootContainer, _layoutParams);
            return;
        }

        // Restore regular subtitle card padding and appearance.
        _bubbleLabelView.Visibility = ViewStates.Gone;
        _rootContainer.SetPadding(
            AndroidUiFactory.DpToPx(_context, 16),
            AndroidUiFactory.DpToPx(_context, 10),
            AndroidUiFactory.DpToPx(_context, 16),
            AndroidUiFactory.DpToPx(_context, 10));
        _backgroundDrawable.SetColor(Color.Argb(_styleSettings.GetBackgroundAlphaByte(), 16, 18, 22));
        _backgroundDrawable.SetCornerRadius(AndroidUiFactory.DpToPx(_context, 14));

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
                _primaryTextView.Text = DragPreviewPlaceholder;
                _primaryTextView.Visibility = ViewStates.Visible;
            }
        }
        else
        {
            _backgroundDrawable.SetStroke(0, Color.Transparent);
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

        _layoutParams.X = nextX;
        _layoutParams.Y = Math.Max(0, nextY);
        _windowManager.UpdateViewLayout(_rootContainer, _layoutParams);
    }

    private void CommitDragOffset()
    {
        if (_layoutParams is null)
        {
            return;
        }

        PersistAndNotify(_styleSettings with
        {
            OffsetX = _layoutParams.X,
            OffsetY = _layoutParams.Y
        });
    }

    private void OnBubbleTapped()
    {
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
        var toggled = _styleSettings with { IsRollUpMode = !_styleSettings.IsRollUpMode };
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

    private sealed class OverlayTouchListener(OverlayWindowManager owner) : Java.Lang.Object, View.IOnTouchListener
    {
        private readonly float _tapSlopPx = AndroidUiFactory.DpToPx(owner._context, 10);
        private float _downRawX;
        private float _downRawY;
        private int _initialX;
        private int _initialY;
        private bool _moved;
        private long _lastTapTimeMs;

        public bool OnTouch(View? v, MotionEvent? e)
        {
            if (e is null || owner._layoutParams is null)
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
                    _downRawX = e.RawX;
                    _downRawY = e.RawY;
                    _initialX = owner._layoutParams.X;
                    _initialY = owner._layoutParams.Y;
                    _moved = false;
                    return true;

                case MotionEventActions.Move:
                    var dx = e.RawX - _downRawX;
                    var dy = _downRawY - e.RawY;
                    if (!_moved && (MathF.Abs(dx) > _tapSlopPx || MathF.Abs(dy) > _tapSlopPx))
                    {
                        _moved = true;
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
