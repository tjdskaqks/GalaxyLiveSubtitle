using Android.Content;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Platform;

/// <summary>
/// Persists overlay style preferences and selected active model IDs in private SharedPreferences.
/// </summary>
public sealed class OverlayPreferencesStore
{
    private const string PreferencesName = "galaxy_live_subtitle_prefs";
    private const string KeyFontSizeSp = "overlay_font_size_sp";
    private const string KeyBackgroundAlphaPercent = "overlay_bg_alpha_percent";
    private const string KeyOffsetX = "overlay_offset_x";
    private const string KeyOffsetY = "overlay_offset_y";
    private const string KeyActiveVadModelId = "active_vad_model_id";
    private const string KeyActiveSttModelId = "active_stt_model_id";
    private const string KeyActiveMtModelId = "active_mt_model_id";

    private readonly ISharedPreferences _preferences;
    private readonly Lock _lock = new();

    public OverlayPreferencesStore(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var appContext = context.ApplicationContext ?? context;
        _preferences = appContext.GetSharedPreferences(PreferencesName, FileCreationMode.Private)
            ?? throw new InvalidOperationException("Failed to initialize SharedPreferences.");
    }

    public OverlayStyleSettings LoadStyleSettings()
    {
        lock (_lock)
        {
            var fontSizeSp = _preferences.GetFloat(KeyFontSizeSp, OverlayStyleSettings.DefaultFontSizeSp);
            var alphaPercent = _preferences.GetInt(KeyBackgroundAlphaPercent, OverlayStyleSettings.DefaultBackgroundAlphaPercent);
            var offsetX = _preferences.GetInt(KeyOffsetX, 0);
            var offsetY = _preferences.GetInt(KeyOffsetY, 96);

            return new OverlayStyleSettings(
                fontSizeSp: fontSizeSp,
                backgroundAlphaPercent: alphaPercent,
                offsetX: offsetX,
                offsetY: offsetY,
                isDragEditMode: false);
        }
    }

    public void SaveStyleSettings(OverlayStyleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_lock)
        {
            using var editor = _preferences.Edit();
            if (editor is null)
            {
                return;
            }

            editor.PutFloat(KeyFontSizeSp, settings.FontSizeSp);
            editor.PutInt(KeyBackgroundAlphaPercent, settings.BackgroundAlphaPercent);
            editor.PutInt(KeyOffsetX, settings.OffsetX);
            editor.PutInt(KeyOffsetY, settings.OffsetY);
            editor.Apply();
        }
    }

    public ActiveModelSelection LoadActiveModelSelection()
    {
        lock (_lock)
        {
            return new ActiveModelSelection(
                ActiveVadModelId: _preferences.GetString(KeyActiveVadModelId, null),
                ActiveSttModelId: _preferences.GetString(KeyActiveSttModelId, null),
                ActiveTranslationModelId: _preferences.GetString(KeyActiveMtModelId, null));
        }
    }

    public void SaveActiveModelId(ModelCategory category, string? modelId)
    {
        lock (_lock)
        {
            using var editor = _preferences.Edit();
            if (editor is null)
            {
                return;
            }

            switch (category)
            {
                case ModelCategory.Vad:
                    PutOrRemove(editor, KeyActiveVadModelId, modelId);
                    break;
                case ModelCategory.Stt:
                    PutOrRemove(editor, KeyActiveSttModelId, modelId);
                    break;
                case ModelCategory.Mt:
                    PutOrRemove(editor, KeyActiveMtModelId, modelId);
                    break;
                case ModelCategory.Omni:
                    PutOrRemove(editor, KeyActiveSttModelId, modelId);
                    PutOrRemove(editor, KeyActiveMtModelId, modelId);
                    break;
            }

            editor.Apply();
        }
    }

    private static void PutOrRemove(ISharedPreferencesEditor editor, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            editor.Remove(key);
        }
        else
        {
            editor.PutString(key, value);
        }
    }
}
