using Android.Animation;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Provider;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace GalaxyLiveSubtitle.Android.Platform;

public enum SemanticHapticType
{
    Confirm,
    ToggleOn,
    ToggleOff,
    SegmentTick
}

/// <summary>
/// Custom TextView that draws a crisp round-joined stroke behind the text fill when OutlineWidthPx > 0,
/// enabling true WCAG-oriented outline subtitles over bright short-form video without opaque boxes.
/// </summary>
public sealed class OutlinedSubtitleTextView : TextView
{
    private float _outlineWidthPx;
    private Color _outlineColor = Color.Black;
    private bool _isDrawingStroke;

    public OutlinedSubtitleTextView(Context context)
        : base(context)
    {
    }

    public OutlinedSubtitleTextView(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    public void ConfigureOutline(float widthPx, Color outlineColor)
    {
        _outlineWidthPx = Math.Max(0f, widthPx);
        _outlineColor = outlineColor;
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_outlineWidthPx <= 0.1f || _isDrawingStroke)
        {
            base.OnDraw(canvas);
            return;
        }

        var paint = Paint;
        if (paint is null)
        {
            base.OnDraw(canvas);
            return;
        }

        var savedTextColors = TextColors;
        var savedStyle = paint.GetStyle();
        var savedStrokeWidth = paint.StrokeWidth;
        var savedStrokeJoin = paint.StrokeJoin;

        _isDrawingStroke = true;
        try
        {
            paint.SetStyle(global::Android.Graphics.Paint.Style.Stroke);
            paint.StrokeWidth = _outlineWidthPx * 2f;
            paint.StrokeJoin = global::Android.Graphics.Paint.Join.Round;
            SetTextColor(_outlineColor);
            base.OnDraw(canvas);
        }
        finally
        {
            paint.SetStyle(savedStyle);
            paint.StrokeWidth = savedStrokeWidth;
            paint.StrokeJoin = savedStrokeJoin;
            if (savedTextColors is not null)
            {
                SetTextColor(savedTextColors);
            }

            _isDrawingStroke = false;
        }

        base.OnDraw(canvas);
    }
}

/// <summary>
/// Samsung One UI OLED-dark view factory and ergonomic helpers grounded in CHI/MobileHCI thumb reachability,
/// Material 3 Expressive connected button groups, WCAG 2.2 >=48dp touch targets, and semantic Android haptics.
/// </summary>
public static class AndroidUiFactory
{
    // Samsung One UI OLED-friendly 3-tier semantic tokens (True Black canvas + tonal elevation + translucent specular hairlines)
    public static readonly Color CanvasOledBlack = Color.Rgb(0, 0, 0);
    public static readonly Color ChromeBar = Color.Rgb(8, 11, 18);
    public static readonly Color DockSurface = Color.Rgb(12, 16, 24);
    public static readonly Color CardSurface = Color.Rgb(20, 25, 35);
    public static readonly Color CardStroke = Color.Rgb(36, 46, 64);
    public static readonly Color SubSurface = Color.Rgb(28, 36, 50);
    public static readonly Color BorderHairline = Color.Argb(28, 255, 255, 255);
    public static readonly Color BorderStrong = Color.Argb(52, 255, 255, 255);
    public static readonly Color AccentCyan = Color.Rgb(56, 189, 248);
    public static readonly Color AccentBlue = Color.Rgb(2, 132, 199);
    public static readonly Color AccentSelectedBg = Color.Rgb(14, 74, 110);
    public static readonly Color TextPrimary = Color.White;
    public static readonly Color TextSecondary = Color.Rgb(203, 213, 225);
    public static readonly Color TextMuted = Color.Rgb(148, 163, 184);
    public static readonly Color InfoBg = Color.Rgb(30, 58, 138);
    public static readonly Color InfoFg = Color.Rgb(191, 219, 254);
    public static readonly Color SuccessBg = Color.Rgb(6, 95, 70);
    public static readonly Color SuccessFg = Color.Rgb(167, 243, 208);
    public static readonly Color SuccessSolid = Color.Rgb(5, 150, 105);
    public static readonly Color WarnBg = Color.Rgb(69, 26, 3);
    public static readonly Color WarnFg = Color.Rgb(254, 243, 199);
    public static readonly Color WarnBorder = Color.Rgb(251, 191, 36);
    public static readonly Color WarnSolid = Color.Rgb(217, 119, 6);
    public static readonly Color DangerRed = Color.Rgb(220, 38, 38);
    public static readonly Color NeutralBg = Color.Rgb(51, 65, 85);
    public static readonly Color NeutralFg = Color.Rgb(226, 232, 240);
    public static readonly Color RippleLight = Color.Argb(48, 255, 255, 255);

    // Emil Kowalski motion physics & <300ms UI duration budget (DESIGN.md)
    public const long DurationPressMs = 110;
    public const long DurationFadeInMs = 140;
    public const long DurationFadeOutMs = 200;
    public const long DurationTabMs = 180;
    public const long DurationStateMs = 160;
    public const float DefaultPressScale = 0.97f;

    public static ITimeInterpolator CreateEaseOutInterpolator()
        => new PathInterpolator(0.23f, 1f, 0.32f, 1f);

    public static ITimeInterpolator CreateSheetInterpolator()
        => new PathInterpolator(0.32f, 0.72f, 0f, 1f);

    public static bool IsReducedMotionEnabled(Context? context)
    {
        try
        {
            if (!ValueAnimator.AreAnimatorsEnabled())
            {
                return true;
            }

            if (context?.ContentResolver is { } resolver)
            {
                var scale = Settings.Global.GetFloat(resolver, Settings.Global.AnimatorDurationScale, 1f);
                if (scale <= 0f)
                {
                    return true;
                }
            }
        }
        catch
        {
            // Safe fallback when system animator settings are unavailable.
        }

        return false;
    }

    public static int DpToPx(Context context, float dp)
    {
        ArgumentNullException.ThrowIfNull(context);
        var density = context.Resources?.DisplayMetrics?.Density ?? 3f;
        return (int)Math.Round(dp * density);
    }

    public static Color FromArgbUInt(uint argb) => Color.Argb(
        (int)((argb >> 24) & 0xFF),
        (int)((argb >> 16) & 0xFF),
        (int)((argb >> 8) & 0xFF),
        (int)(argb & 0xFF));

    public static void PerformSemanticHaptic(View? view, SemanticHapticType type)
    {
        if (view is null)
        {
            return;
        }

        // Official Android SDK HapticFeedbackConstants integer codes:
        // CONFIRM=16 (API 30+), TOGGLE_ON=21 (API 34+), TOGGLE_OFF=22 (API 34+), SEGMENT_TICK=26 (API 34+)
        var feedback = type switch
        {
            SemanticHapticType.Confirm => OperatingSystem.IsAndroidVersionAtLeast(30)
                ? (FeedbackConstants)16
                : FeedbackConstants.VirtualKey,
            SemanticHapticType.ToggleOn => OperatingSystem.IsAndroidVersionAtLeast(34)
                ? (FeedbackConstants)21
                : FeedbackConstants.ClockTick,
            SemanticHapticType.ToggleOff => OperatingSystem.IsAndroidVersionAtLeast(34)
                ? (FeedbackConstants)22
                : FeedbackConstants.ClockTick,
            _ => OperatingSystem.IsAndroidVersionAtLeast(34)
                ? (FeedbackConstants)26
                : FeedbackConstants.ClockTick
        };

        view.PerformHapticFeedback(feedback);
    }

    public static Intent CreateOverlayPermissionIntent(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new Intent(
            Settings.ActionManageOverlayPermission,
            global::Android.Net.Uri.Parse($"package:{context.PackageName}"));
    }

    public static GradientDrawable CreateRoundedBackground(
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

    public static Drawable CreateRippleRoundedBackground(
        Color fillColor,
        int radiusPx,
        Color? strokeColor = null,
        int strokeWidthPx = 0)
    {
        var content = CreateRoundedBackground(fillColor, radiusPx, strokeColor, strokeWidthPx);
        var mask = CreateRoundedBackground(Color.White, radiusPx);
        return new RippleDrawable(ColorStateList.ValueOf(RippleLight), content, mask);
    }

    public static void AttachPressScaleFeedback(View view, float pressedScale = DefaultPressScale)
    {
        ArgumentNullException.ThrowIfNull(view);
        view.SetOnTouchListener(new PressScaleTouchListener(pressedScale));
    }

    public static Drawable? CreateTintedIconDrawable(Context context, int drawableResId, int sizeDp, Color tintColor)
    {
        ArgumentNullException.ThrowIfNull(context);
        var drawable = context.GetDrawable(drawableResId)?.Mutate();
        if (drawable is null)
        {
            return null;
        }

        var sizePx = DpToPx(context, sizeDp);
        drawable.SetBounds(0, 0, sizePx, sizePx);
        drawable.SetTint(tintColor);
        return drawable;
    }

    public static void ApplyLeadingIcon(
        Context context,
        TextView textView,
        int drawableResId,
        int sizeDp,
        Color tintColor,
        int paddingDp = 6)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(textView);
        var icon = CreateTintedIconDrawable(context, drawableResId, sizeDp, tintColor);
        textView.SetCompoundDrawablesRelative(icon, null, null, null);
        textView.CompoundDrawablePadding = DpToPx(context, paddingDp);
    }

    public static void StyleSeekBar(Context context, SeekBar seekBar)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(seekBar);
        seekBar.ProgressTintList = ColorStateList.ValueOf(AccentCyan);
        seekBar.ProgressBackgroundTintList = ColorStateList.ValueOf(NeutralBg);
        seekBar.ThumbTintList = ColorStateList.ValueOf(TextPrimary);
    }

    public static void StyleProgressBar(Context context, ProgressBar progressBar)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progressBar);
        progressBar.ProgressTintList = ColorStateList.ValueOf(AccentCyan);
        progressBar.ProgressBackgroundTintList = ColorStateList.ValueOf(NeutralBg);
    }

    public static StateListDrawable CreateFocusedInputBackground(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var radius = DpToPx(context, 12);
        var focused = CreateRoundedBackground(SubSurface, radius, AccentCyan, Math.Max(1, DpToPx(context, 1.5f)));
        var normal = CreateRoundedBackground(SubSurface, radius, BorderStrong, Math.Max(1, DpToPx(context, 1)));
        var states = new StateListDrawable();
        states.AddState([global::Android.Resource.Attribute.StateFocused], focused);
        states.AddState([], normal);
        return states;
    }

    /// <summary>
    /// Samsung One UI Focus Block card: 24dp rounded corners with subtle translucent specular hairline on OLED black canvas.
    /// </summary>
    public static LinearLayout CreateSectionCard(Context context, int topMarginDp = 12)
    {
        var card = new LinearLayout(context)
        {
            Orientation = Orientation.Vertical,
            Background = CreateRoundedBackground(
                CardSurface,
                DpToPx(context, 24),
                BorderHairline,
                Math.Max(1, DpToPx(context, 1)))
        };
        var pad = DpToPx(context, 16);
        card.SetPadding(pad, pad, pad, pad);
        card.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = DpToPx(context, topMarginDp)
        };
        return card;
    }

    public static TextView CreateSectionHeader(Context context, string text)
        => CreateTextView(context, text, 16f, TextPrimary, bold: true);

    public static TextView CreateTextView(
        Context context,
        string text,
        float sizeSp,
        Color color,
        bool bold = false,
        bool tabularNums = false,
        float lineSpacingMultiplier = 0f)
    {
        var tv = new TextView(context) { Text = text };
        tv.SetTextSize(ComplexUnitType.Sp, sizeSp);
        tv.SetTextColor(color);
        if (bold)
        {
            tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        }

        if (tabularNums)
        {
            tv.FontFeatureSettings = "tnum";
        }

        if (lineSpacingMultiplier > 0f)
        {
            tv.SetLineSpacing(0f, lineSpacingMultiplier);
        }

        return tv;
    }

    public static TextView CreatePillBadge(Context context, string text, Color backgroundColor, Color textColor)
    {
        var badge = CreateTextView(context, text, 11.5f, textColor, bold: true);
        badge.SetPadding(DpToPx(context, 10), DpToPx(context, 4), DpToPx(context, 10), DpToPx(context, 4));
        badge.Background = CreateRoundedBackground(backgroundColor, DpToPx(context, 999));
        return badge;
    }

    public static void SetPillColor(Context context, TextView badge, Color backgroundColor, Color textColor)
    {
        badge.SetTextColor(textColor);
        badge.Background = CreateRoundedBackground(backgroundColor, DpToPx(context, 999));
    }

    public static Button CreateActionButton(Context context, string text, Color backgroundColor, bool compact = false)
    {
        var btn = new Button(context) { Text = text };
        btn.SetAllCaps(false);
        btn.SetTextSize(ComplexUnitType.Sp, compact ? 12.5f : 13.5f);
        btn.SetTextColor(Color.White);
        btn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        btn.SetMinimumHeight(DpToPx(context, 48)); // WCAG 2.2 / Material 3 minimum 48dp touch target
        btn.SetPadding(
            DpToPx(context, compact ? 12 : 14),
            DpToPx(context, 10),
            DpToPx(context, compact ? 12 : 14),
            DpToPx(context, 10));
        SetButtonColor(context, btn, backgroundColor);
        AttachPressScaleFeedback(btn);
        return btn;
    }

    public static void SetButtonColor(Context context, Button button, Color backgroundColor)
        => button.Background = CreateRippleRoundedBackground(backgroundColor, DpToPx(context, 12));

    public static void ApplyButtonEnabledState(Button button, bool enabled)
    {
        button.Enabled = enabled;
        button.Alpha = enabled ? 1f : 0.45f;
    }

    public static LinearLayout CreateHeaderRow(Context context, View leftView, View rightView)
    {
        var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.AddView(leftView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = DpToPx(context, 8)
        });
        row.AddView(rightView);
        return row;
    }

    public static LinearLayout CreateTwoColumnRow(
        Context context,
        View leftView,
        View rightView,
        int topMarginDp = 0,
        int gapDp = 8)
    {
        var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        row.AddView(leftView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = DpToPx(context, gapDp)
        });
        row.AddView(rightView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        if (topMarginDp > 0)
        {
            row.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = DpToPx(context, topMarginDp)
            };
        }

        return row;
    }

    public static Switch CreateToggleSwitch(
        Context context,
        string label,
        Action<bool> onChanged,
        Func<bool> isSuppressed)
    {
        var sw = new Switch(context)
        {
            Text = label,
            ShowText = false,
            SwitchMinWidth = DpToPx(context, 52),
            SwitchPadding = DpToPx(context, 12),
            TrackDrawable = CreateHighContrastSwitchTrack(context),
            ThumbDrawable = CreateHighContrastSwitchThumb(context),
            TrackTintList = null,
            ThumbTintList = null
        };
        sw.SetTextColor(TextPrimary);
        sw.SetTextSize(ComplexUnitType.Sp, 13.5f);
        sw.SetMinimumHeight(DpToPx(context, 48));
        sw.SetPadding(0, DpToPx(context, 6), 0, DpToPx(context, 6));
        sw.CheckedChange += (_, e) =>
        {
            if (!isSuppressed())
            {
                PerformSemanticHaptic(sw, e.IsChecked ? SemanticHapticType.ToggleOn : SemanticHapticType.ToggleOff);
                onChanged(e.IsChecked);
            }
        };
        return sw;
    }

    private static StateListDrawable CreateHighContrastSwitchTrack(Context context)
    {
        var trackWidth = DpToPx(context, 52);
        var trackHeight = DpToPx(context, 28);
        var radius = DpToPx(context, 14);
        var stroke = Math.Max(1, DpToPx(context, 1.5f));

        var checkedTrack = CreateRoundedBackground(AccentBlue, radius, AccentCyan, stroke);
        checkedTrack.SetSize(trackWidth, trackHeight);

        var uncheckedTrack = CreateRoundedBackground(
            Color.Rgb(51, 65, 85),
            radius,
            Color.Rgb(148, 163, 184),
            stroke);
        uncheckedTrack.SetSize(trackWidth, trackHeight);

        var states = new StateListDrawable();
        states.AddState([global::Android.Resource.Attribute.StateChecked], checkedTrack);
        states.AddState([], uncheckedTrack);
        return states;
    }

    private static StateListDrawable CreateHighContrastSwitchThumb(Context context)
    {
        var thumbSize = DpToPx(context, 24);
        var stroke = Math.Max(1, DpToPx(context, 2));

        var checkedThumb = new GradientDrawable();
        checkedThumb.SetShape(ShapeType.Oval);
        checkedThumb.SetSize(thumbSize, thumbSize);
        checkedThumb.SetColor(Color.White);
        checkedThumb.SetStroke(stroke, AccentBlue);

        var uncheckedThumb = new GradientDrawable();
        uncheckedThumb.SetShape(ShapeType.Oval);
        uncheckedThumb.SetSize(thumbSize, thumbSize);
        uncheckedThumb.SetColor(Color.Rgb(226, 232, 240));
        uncheckedThumb.SetStroke(stroke, Color.Rgb(51, 65, 85));

        var states = new StateListDrawable();
        states.AddState([global::Android.Resource.Attribute.StateChecked], checkedThumb);
        states.AddState([], uncheckedThumb);
        return states;
    }

    /// <summary>
    /// Material 3 Expressive Connected Button Group replacing clunky dropdown Spinners for 2-4 mutually exclusive choices.
    /// Ensures >= 48dp touch height and semantic segment haptics.
    /// </summary>
    public static (LinearLayout Container, Action<int> SetSelected) CreateConnectedButtonGroup(
        Context context,
        string? label,
        string[] options,
        int initialIndex,
        Action<int> onSelected,
        Func<bool> isSuppressed)
    {
        var wrapper = new LinearLayout(context) { Orientation = Orientation.Vertical };
        wrapper.SetPadding(0, DpToPx(context, 8), 0, DpToPx(context, 4));

        if (!string.IsNullOrWhiteSpace(label))
        {
            var labelView = CreateTextView(context, label, 13f, TextSecondary, bold: true);
            labelView.SetPadding(0, 0, 0, DpToPx(context, 6));
            wrapper.AddView(labelView);
        }

        var strip = new LinearLayout(context)
        {
            Orientation = Orientation.Horizontal,
            Background = CreateRoundedBackground(SubSurface, DpToPx(context, 16), BorderHairline, Math.Max(1, DpToPx(context, 1)))
        };
        var stripPad = DpToPx(context, 4);
        strip.SetPadding(stripPad, stripPad, stripPad, stripPad);

        var buttons = new TextView[options.Length];
        var currentIndex = initialIndex < 0 ? -1 : Math.Clamp(initialIndex, 0, Math.Max(0, options.Length - 1));

        void ApplyVisualSelection(int selectedIdx)
        {
            currentIndex = selectedIdx;
            for (var i = 0; i < buttons.Length; i++)
            {
                var isSelected = i == selectedIdx;
                buttons[i].Background = isSelected
                    ? CreateRippleRoundedBackground(AccentBlue, DpToPx(context, 12))
                    : CreateRippleRoundedBackground(Color.Transparent, DpToPx(context, 12));
                buttons[i].SetTextColor(isSelected ? Color.White : TextSecondary);
                buttons[i].SetTypeface(Typeface.DefaultBold, isSelected ? TypefaceStyle.Bold : TypefaceStyle.Normal);
            }
        }

        for (var i = 0; i < options.Length; i++)
        {
            var capturedIndex = i;
            var segment = CreateTextView(context, options[i], 12.5f, TextSecondary);
            segment.Gravity = GravityFlags.Center;
            segment.SetMinimumHeight(DpToPx(context, 48));
            segment.SetPadding(DpToPx(context, 8), DpToPx(context, 8), DpToPx(context, 8), DpToPx(context, 8));
            segment.Clickable = true;
            AttachPressScaleFeedback(segment);
            segment.Click += (_, _) =>
            {
                if (isSuppressed() || capturedIndex == currentIndex)
                {
                    return;
                }

                PerformSemanticHaptic(segment, SemanticHapticType.SegmentTick);
                ApplyVisualSelection(capturedIndex);
                onSelected(capturedIndex);
            };
            buttons[i] = segment;
            strip.AddView(segment, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }

        ApplyVisualSelection(currentIndex);
        wrapper.AddView(strip, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        return (wrapper, idx => ApplyVisualSelection(Math.Clamp(idx, 0, Math.Max(0, buttons.Length - 1))));
    }

    /// <summary>
    /// Horizontally scrollable Choice/Filter Chip row with >=48dp touch height for 3-6 options (Language Hint, Themes, Categories).
    /// </summary>
    public static (LinearLayout Container, Action<int> SetSelected) CreateScrollableChipRow(
        Context context,
        string? label,
        string[] options,
        int initialIndex,
        Action<int> onSelected,
        Func<bool> isSuppressed)
    {
        var wrapper = new LinearLayout(context) { Orientation = Orientation.Vertical };
        wrapper.SetPadding(0, DpToPx(context, 8), 0, DpToPx(context, 4));

        if (!string.IsNullOrWhiteSpace(label))
        {
            var labelView = CreateTextView(context, label, 13f, TextSecondary, bold: true);
            labelView.SetPadding(0, 0, 0, DpToPx(context, 6));
            wrapper.AddView(labelView);
        }

        var hScroll = new HorizontalScrollView(context)
        {
            HorizontalScrollBarEnabled = false
        };
        var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        var chips = new TextView[options.Length];
        var currentIndex = initialIndex < 0 ? -1 : Math.Clamp(initialIndex, 0, Math.Max(0, options.Length - 1));

        void ApplySelection(int selectedIdx)
        {
            currentIndex = selectedIdx;
            for (var i = 0; i < chips.Length; i++)
            {
                var isSelected = i == selectedIdx;
                chips[i].Background = isSelected
                    ? CreateRippleRoundedBackground(AccentSelectedBg, DpToPx(context, 999), AccentCyan, DpToPx(context, 1.5f))
                    : CreateRippleRoundedBackground(SubSurface, DpToPx(context, 999), BorderHairline, Math.Max(1, DpToPx(context, 1)));
                chips[i].SetTextColor(isSelected ? Color.White : TextSecondary);
                chips[i].SetTypeface(Typeface.DefaultBold, isSelected ? TypefaceStyle.Bold : TypefaceStyle.Normal);
            }
        }

        for (var i = 0; i < options.Length; i++)
        {
            var captured = i;
            var chip = CreateTextView(context, options[i], 12.5f, TextSecondary);
            chip.Gravity = GravityFlags.Center;
            chip.SetMinimumHeight(DpToPx(context, 48));
            chip.SetPadding(DpToPx(context, 14), DpToPx(context, 8), DpToPx(context, 14), DpToPx(context, 8));
            chip.Clickable = true;
            AttachPressScaleFeedback(chip);
            chip.Click += (_, _) =>
            {
                if (isSuppressed() || captured == currentIndex)
                {
                    return;
                }

                PerformSemanticHaptic(chip, SemanticHapticType.SegmentTick);
                ApplySelection(captured);
                onSelected(captured);
            };
            chips[i] = chip;
            row.AddView(chip, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent,
                ViewGroup.LayoutParams.WrapContent)
            {
                RightMargin = DpToPx(context, 8)
            });
        }

        ApplySelection(currentIndex);
        hScroll.AddView(row);
        wrapper.AddView(hScroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        return (wrapper, idx => ApplySelection(idx < 0 ? -1 : Math.Clamp(idx, 0, Math.Max(0, chips.Length - 1))));
    }

    private sealed class PressScaleTouchListener : Java.Lang.Object, View.IOnTouchListener
    {
        private readonly float _pressedScale;

        public PressScaleTouchListener(float pressedScale)
            : base()
        {
            _pressedScale = Math.Clamp(pressedScale, 0.90f, 0.99f);
        }

        public PressScaleTouchListener()
            : base()
        {
            _pressedScale = DefaultPressScale;
        }

        public PressScaleTouchListener(IntPtr javaReference, JniHandleOwnership transfer)
            : base(javaReference, transfer)
        {
            _pressedScale = DefaultPressScale;
        }

        public bool OnTouch(View? v, MotionEvent? e)
        {
            if (v is null || e is null || !v.Enabled || IsReducedMotionEnabled(v.Context))
            {
                return false;
            }

            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    v.Animate()?.Cancel();
                    v.Animate()?
                        .ScaleX(_pressedScale)?
                        .ScaleY(_pressedScale)?
                        .SetDuration(DurationPressMs)?
                        .SetInterpolator(CreateEaseOutInterpolator())?
                        .Start();
                    break;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    v.Animate()?.Cancel();
                    v.Animate()?
                        .ScaleX(1f)?
                        .ScaleY(1f)?
                        .SetDuration(DurationPressMs)?
                        .SetInterpolator(CreateEaseOutInterpolator())?
                        .Start();
                    break;
            }

            // Never consume touch events so Click handlers and RippleDrawable run uninterrupted.
            return false;
        }
    }
}
