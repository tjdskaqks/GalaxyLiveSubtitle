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
/// Manages the floating 2-tier live subtitle overlay via Android WindowManager.
/// Enforces touch pass-through (<see cref="WindowManagerFlags.NotTouchable"/>) by default and
/// switches dynamically to drag-edit mode on user toggle.
/// </summary>
public sealed class OverlayWindowManager : ISubtitleDisplaySink, IDisposable
{
    private const long FadeOutAnimationDurationMs = 350;

    private const WindowManagerFlags PassiveOverlayFlags =
        WindowManagerFlags.NotFocusable |
        WindowManagerFlags.NotTouchable |
        WindowManagerFlags.LayoutInScreen;

    private const WindowManagerFlags DragEditOverlayFlags =
        WindowManagerFlags.NotFocusable |
        WindowManagerFlags.LayoutInScreen;

    private readonly Context _context;
    private readonly IWindowManager _windowManager;
    private readonly OverlayPreferencesStore _preferencesStore;
    private readonly Action<OverlayStyleSettings>? _onPositionPersisted;
    private readonly Handler _mainHandler;

    private OverlayStyleSettings _styleSettings;
    private LinearLayout? _rootContainer;
    private GradientDrawable? _backgroundDrawable;
    private TextView? _dragHintView;
    private TextView? _previewTextView;
    private TextView? _primaryTextView;
    private WindowManagerLayoutParams? _layoutParams;
    private DragTouchListener? _dragTouchListener;

    private bool _isAttached;
    private bool _disposed;

    public OverlayWindowManager(
        Context context,
        OverlayPreferencesStore preferencesStore,
        OverlayStyleSettings initialStyle,
        Action<OverlayStyleSettings>? onPositionPersisted = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(preferencesStore);
        ArgumentNullException.ThrowIfNull(initialStyle);

        _context = context.ApplicationContext ?? context;
        _windowManager = _context.GetSystemService(Context.WindowService).JavaCast<IWindowManager>()
            ?? throw new InvalidOperationException("Android WindowManager service is unavailable.");
        _preferencesStore = preferencesStore;
        _styleSettings = initialStyle;
        _onPositionPersisted = onPositionPersisted;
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
            ApplyDragEditModeInternal(_styleSettings.IsDragEditMode);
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
                _dragTouchListener?.Dispose();
                _dragTouchListener = null;
                _rootContainer = null;
                _backgroundDrawable = null;
                _dragHintView = null;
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

            var dragChanged = _styleSettings.IsDragEditMode != settings.IsDragEditMode;
            _styleSettings = settings;

            if (!_isAttached)
            {
                return;
            }

            ApplyStyleInternal(settings, updateWindowLayout: true);
            if (dragChanged)
            {
                ApplyDragEditModeInternal(settings.IsDragEditMode);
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

            ApplyDragEditModeInternal(enabled);
        });
    }

    public void OnSubtitleChanged(SubtitleState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        RunOnMainThread(() =>
        {
            if (_disposed || !_isAttached || _rootContainer is null || _previewTextView is null || _primaryTextView is null)
            {
                return;
            }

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
                    _rootContainer.Animate()?.Cancel();
                    _rootContainer.Alpha = 1f;
                    _rootContainer.Visibility = ViewStates.Visible;
                    _previewTextView.Text = state.PreviewSourceText ?? string.Empty;
                    _previewTextView.Visibility = string.IsNullOrWhiteSpace(state.PreviewSourceText)
                        ? ViewStates.Gone
                        : ViewStates.Visible;
                    _primaryTextView.Text = string.Empty;
                    _primaryTextView.Visibility = ViewStates.Gone;
                    break;

                case SubtitleStage.FinalKorean:
                case SubtitleStage.StreamingTranslation:
                case SubtitleStage.Translated:
                    _rootContainer.Animate()?.Cancel();
                    _rootContainer.Alpha = 1f;
                    _rootContainer.Visibility = ViewStates.Visible;

                    if (string.IsNullOrWhiteSpace(state.PreviewSourceText))
                    {
                        _previewTextView.Text = string.Empty;
                        _previewTextView.Visibility = ViewStates.Gone;
                    }
                    else
                    {
                        _previewTextView.Text = state.PreviewSourceText;
                        _previewTextView.Visibility = ViewStates.Visible;
                    }

                    _primaryTextView.Text = state.PrimaryKoreanText ?? string.Empty;
                    _primaryTextView.Visibility = string.IsNullOrWhiteSpace(state.PrimaryKoreanText)
                        ? ViewStates.Gone
                        : ViewStates.Visible;
                    break;
            }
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
        var padH = DpToPx(16);
        var padV = DpToPx(10);
        var maxWidthPx = (int)((_context.Resources?.DisplayMetrics?.WidthPixels ?? 1080) * 0.90f);

        _backgroundDrawable = new GradientDrawable();
        _backgroundDrawable.SetCornerRadius(DpToPx(14));
        _backgroundDrawable.SetColor(Color.Argb(_styleSettings.GetBackgroundAlphaByte(), 16, 18, 22));

        _rootContainer = new LinearLayout(_context)
        {
            Orientation = Orientation.Vertical,
            Background = _backgroundDrawable,
            Visibility = _styleSettings.IsDragEditMode ? ViewStates.Visible : ViewStates.Gone,
            Alpha = _styleSettings.IsDragEditMode ? 1f : 0f
        };
        _rootContainer.SetGravity(GravityFlags.CenterHorizontal);
        _rootContainer.SetPadding(padH, padV, padH, padV);

        _dragHintView = new TextView(_context)
        {
            Text = "드래그하여 자막 위치 이동 (완료 후 잠금)",
            Gravity = GravityFlags.Center,
            Visibility = ViewStates.Gone
        };
        _dragHintView.SetTextSize(ComplexUnitType.Sp, 12f);
        _dragHintView.SetTextColor(Color.Rgb(125, 211, 252));
        _dragHintView.SetPadding(0, 0, 0, DpToPx(4));

        _previewTextView = new TextView(_context)
        {
            Gravity = GravityFlags.Center,
            Visibility = ViewStates.Gone
        };
        _previewTextView.SetMaxWidth(maxWidthPx);
        _previewTextView.SetTextSize(ComplexUnitType.Sp, _styleSettings.PreviewFontSizeSp);
        _previewTextView.SetTextColor(Color.Argb(215, 226, 232, 240));
        _previewTextView.SetShadowLayer(3f, 0f, 1.5f, Color.Argb(200, 0, 0, 0));
        _previewTextView.SetPadding(0, 0, 0, DpToPx(2));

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

        _dragTouchListener = new DragTouchListener(this);
        _rootContainer.SetOnTouchListener(_dragTouchListener);
    }

    private void ApplyStyleInternal(OverlayStyleSettings settings, bool updateWindowLayout)
    {
        if (_backgroundDrawable is not null)
        {
            _backgroundDrawable.SetColor(Color.Argb(settings.GetBackgroundAlphaByte(), 16, 18, 22));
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

    private void ApplyDragEditModeInternal(bool enabled)
    {
        if (!_isAttached || _rootContainer is null || _layoutParams is null || _backgroundDrawable is null || _dragHintView is null)
        {
            return;
        }

        _layoutParams.Flags = enabled ? DragEditOverlayFlags : PassiveOverlayFlags;

        if (enabled)
        {
            _rootContainer.Animate()?.Cancel();
            _backgroundDrawable.SetStroke(DpToPx(2), Color.Rgb(56, 189, 248));
            _dragHintView.Visibility = ViewStates.Visible;
            _rootContainer.Alpha = 1f;
            _rootContainer.Visibility = ViewStates.Visible;

            if (_primaryTextView is not null && string.IsNullOrWhiteSpace(_primaryTextView.Text))
            {
                _primaryTextView.Text = "실시간 번역 자막 미리보기";
                _primaryTextView.Visibility = ViewStates.Visible;
            }
        }
        else
        {
            _backgroundDrawable.SetStroke(0, Color.Transparent);
            _dragHintView.Visibility = ViewStates.Gone;

            var hasSubtitle = !string.IsNullOrWhiteSpace(_previewTextView?.Text)
                              || !string.IsNullOrWhiteSpace(_primaryTextView?.Text);
            if (_primaryTextView?.Text == "실시간 번역 자막 미리보기" && string.IsNullOrWhiteSpace(_previewTextView?.Text))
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

        _styleSettings = _styleSettings with
        {
            OffsetX = _layoutParams.X,
            OffsetY = _layoutParams.Y
        };

        _preferencesStore.SaveStyleSettings(_styleSettings);
        _onPositionPersisted?.Invoke(_styleSettings);
    }

    private int DpToPx(int dp)
    {
        var density = _context.Resources?.DisplayMetrics?.Density ?? 3f;
        return (int)Math.Round(dp * density);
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

    private sealed class DragTouchListener(OverlayWindowManager owner) : Java.Lang.Object, View.IOnTouchListener
    {
        private float _downRawX;
        private float _downRawY;
        private int _initialX;
        private int _initialY;

        public bool OnTouch(View? v, MotionEvent? e)
        {
            if (e is null || !owner._styleSettings.IsDragEditMode || owner._layoutParams is null)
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
                    return true;

                case MotionEventActions.Move:
                    var deltaX = (int)Math.Round(e.RawX - _downRawX);
                    var deltaY = (int)Math.Round(_downRawY - e.RawY);
                    owner.UpdateDragOffset(_initialX + deltaX, _initialY + deltaY);
                    return true;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    owner.CommitDragOffset();
                    return true;

                default:
                    return false;
            }
        }
    }
}
