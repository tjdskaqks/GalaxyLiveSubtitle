using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Provider;
using Android.Util;
using Android.Views;
using Android.Widget;

namespace GalaxyLiveSubtitle.Android.Platform;

/// <summary>
/// Shared One UI dark-friendly view factory and platform intent helpers eliminating UI boilerplate duplication
/// across Activities, OverlayWindowManager, and Quick Settings Tile services.
/// </summary>
public static class AndroidUiFactory
{
    public static int DpToPx(Context context, float dp)
    {
        ArgumentNullException.ThrowIfNull(context);
        var density = context.Resources?.DisplayMetrics?.Density ?? 3f;
        return (int)Math.Round(dp * density);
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

    public static LinearLayout CreateSectionCard(Context context, int topMarginDp = 14)
    {
        var card = new LinearLayout(context)
        {
            Orientation = Orientation.Vertical,
            Background = CreateRoundedBackground(Color.Rgb(22, 29, 39), DpToPx(context, 16))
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
        => CreateTextView(context, text, 16f, Color.White, bold: true);

    public static TextView CreateTextView(
        Context context,
        string text,
        float sizeSp,
        Color color,
        bool bold = false)
    {
        var tv = new TextView(context) { Text = text };
        tv.SetTextSize(ComplexUnitType.Sp, sizeSp);
        tv.SetTextColor(color);
        if (bold)
        {
            tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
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

    public static Button CreateActionButton(Context context, string text, Color backgroundColor)
    {
        var btn = new Button(context) { Text = text };
        btn.SetAllCaps(false);
        btn.SetTextSize(ComplexUnitType.Sp, 13f);
        btn.SetTextColor(Color.White);
        btn.SetPadding(DpToPx(context, 12), DpToPx(context, 10), DpToPx(context, 12), DpToPx(context, 10));
        SetButtonColor(context, btn, backgroundColor);
        return btn;
    }

    public static void SetButtonColor(Context context, Button button, Color backgroundColor)
        => button.Background = CreateRoundedBackground(backgroundColor, DpToPx(context, 10));

    public static void ApplyButtonEnabledState(Button button, bool enabled)
    {
        button.Enabled = enabled;
        button.Alpha = enabled ? 1f : 0.45f;
    }

    public static LinearLayout CreateHeaderRow(Context context, View leftView, View rightView)
    {
        var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.AddView(leftView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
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
        var sw = new Switch(context) { Text = label };
        sw.SetTextColor(Color.Rgb(226, 232, 240));
        sw.SetTextSize(ComplexUnitType.Sp, 13.5f);
        sw.SetPadding(0, DpToPx(context, 6), 0, DpToPx(context, 6));
        sw.CheckedChange += (_, e) =>
        {
            if (!isSuppressed())
            {
                onChanged(e.IsChecked);
            }
        };
        return sw;
    }

    public static (LinearLayout Container, Spinner Spinner) CreateSpinnerRow(
        Context context,
        string label,
        string[] options,
        Action<int> onSelected,
        Func<bool> isSuppressed)
    {
        var container = new LinearLayout(context) { Orientation = Orientation.Vertical };
        container.SetPadding(0, DpToPx(context, 8), 0, DpToPx(context, 4));

        var labelView = CreateTextView(context, label, 13f, Color.Rgb(203, 213, 225), bold: true);
        labelView.SetPadding(0, 0, 0, DpToPx(context, 4));
        container.AddView(labelView);

        var spinner = new Spinner(context)
        {
            Background = CreateRoundedBackground(Color.Rgb(30, 41, 59), DpToPx(context, 10), Color.Rgb(51, 65, 85), DpToPx(context, 1))
        };
        spinner.SetPadding(DpToPx(context, 10), DpToPx(context, 6), DpToPx(context, 10), DpToPx(context, 6));

        var adapter = new ArrayAdapter<string>(context, global::Android.Resource.Layout.SimpleSpinnerItem, options);
        adapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        spinner.Adapter = adapter;
        spinner.ItemSelected += (_, e) =>
        {
            if (!isSuppressed() && e.Position >= 0)
            {
                onSelected(e.Position);
            }
        };

        container.AddView(spinner, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        return (container, spinner);
    }
}
