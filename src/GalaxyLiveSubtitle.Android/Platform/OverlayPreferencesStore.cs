using Android.Content;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Ui;

namespace GalaxyLiveSubtitle.Android.Platform;

/// <summary>
/// Persists overlay style preferences, S3 runtime preferences, and selected active model IDs in private SharedPreferences.
/// </summary>
public sealed class OverlayPreferencesStore
{
    private const string PreferencesName = "galaxy_live_subtitle_prefs";
    private const string KeyFontSizeSp = "overlay_font_size_sp";
    private const string KeyBackgroundAlphaPercent = "overlay_bg_alpha_percent";
    private const string KeyOffsetX = "overlay_offset_x";
    private const string KeyOffsetY = "overlay_offset_y";
    private const string KeyLandscapeOffsetX = "overlay_landscape_offset_x";
    private const string KeyLandscapeOffsetY = "overlay_landscape_offset_y";
    private const string KeyHasCustomLandscapePosition = "overlay_has_custom_landscape";
    private const string KeyDisplayMode = "overlay_display_mode";
    private const string KeyIsRollUpMode = "overlay_rollup_mode";
    private const string KeyIsMinimizedBubble = "overlay_minimized_bubble";
    private const string KeyThemePreset = "overlay_theme_preset";
    private const string KeyPositionPreset = "overlay_position_preset";
    private const string KeyBilingualOrder = "overlay_bilingual_order";

    private const string KeyAudioSource = "runtime_audio_source";
    private const string KeyLanguageHint = "runtime_language_hint";
    private const string KeyPerformancePreset = "runtime_performance_preset";
    private const string KeyShowSoundEventLabels = "runtime_show_sound_events";
    private const string KeyMaskProfanity = "runtime_mask_profanity";
    private const string KeyGlossaryText = "runtime_glossary_text";
    private const string KeyAutoFallbackToMicrophone = "runtime_auto_fallback_mic";
    private const string KeyMicrophoneSpeakerBoost = "runtime_mic_speaker_boost";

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
            var landscapeOffsetX = _preferences.GetInt(KeyLandscapeOffsetX, 0);
            var landscapeOffsetY = _preferences.GetInt(KeyLandscapeOffsetY, 96);
            var hasCustomLandscape = _preferences.GetBoolean(KeyHasCustomLandscapePosition, false);
            var displayModeRaw = _preferences.GetInt(KeyDisplayMode, (int)SubtitleDisplayMode.Bilingual);
            var displayMode = Enum.IsDefined(typeof(SubtitleDisplayMode), displayModeRaw)
                ? (SubtitleDisplayMode)displayModeRaw
                : SubtitleDisplayMode.Bilingual;
            var isRollUp = _preferences.GetBoolean(KeyIsRollUpMode, false);
            var isMinimized = _preferences.GetBoolean(KeyIsMinimizedBubble, false);
            var themeRaw = _preferences.GetInt(KeyThemePreset, (int)SubtitleThemePreset.CinemaScrim);
            var themePreset = Enum.IsDefined(typeof(SubtitleThemePreset), themeRaw)
                ? (SubtitleThemePreset)themeRaw
                : SubtitleThemePreset.CinemaScrim;
            var posRaw = _preferences.GetInt(KeyPositionPreset, (int)OverlayPositionPreset.ShortFormSafe);
            var positionPreset = Enum.IsDefined(typeof(OverlayPositionPreset), posRaw)
                ? (OverlayPositionPreset)posRaw
                : OverlayPositionPreset.ShortFormSafe;
            var orderRaw = _preferences.GetInt(KeyBilingualOrder, (int)BilingualLineOrder.KoreanTop);
            var bilingualOrder = Enum.IsDefined(typeof(BilingualLineOrder), orderRaw)
                ? (BilingualLineOrder)orderRaw
                : BilingualLineOrder.KoreanTop;

            return new OverlayStyleSettings(
                fontSizeSp: fontSizeSp,
                backgroundAlphaPercent: alphaPercent,
                offsetX: offsetX,
                offsetY: offsetY,
                isDragEditMode: false,
                displayMode: displayMode,
                isRollUpMode: isRollUp,
                isMinimizedBubble: isMinimized,
                themePreset: themePreset,
                positionPreset: positionPreset,
                bilingualOrder: bilingualOrder,
                landscapeOffsetX: landscapeOffsetX,
                landscapeOffsetY: landscapeOffsetY,
                hasCustomLandscapePosition: hasCustomLandscape);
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
            editor.PutInt(KeyLandscapeOffsetX, settings.LandscapeOffsetX);
            editor.PutInt(KeyLandscapeOffsetY, settings.LandscapeOffsetY);
            editor.PutBoolean(KeyHasCustomLandscapePosition, settings.HasCustomLandscapePosition);
            editor.PutInt(KeyDisplayMode, (int)settings.DisplayMode);
            editor.PutBoolean(KeyIsRollUpMode, settings.IsRollUpMode);
            editor.PutBoolean(KeyIsMinimizedBubble, settings.IsMinimizedBubble);
            editor.PutInt(KeyThemePreset, (int)settings.ThemePreset);
            editor.PutInt(KeyPositionPreset, (int)settings.PositionPreset);
            editor.PutInt(KeyBilingualOrder, (int)settings.BilingualOrder);
            editor.Apply();
        }
    }

    public SubtitleRuntimePreferences LoadRuntimePreferences()
    {
        lock (_lock)
        {
            var audioRaw = _preferences.GetInt(KeyAudioSource, (int)AudioSourceMode.InternalMedia);
            var audioSource = Enum.IsDefined(typeof(AudioSourceMode), audioRaw)
                ? (AudioSourceMode)audioRaw
                : AudioSourceMode.InternalMedia;

            var langRaw = _preferences.GetInt(KeyLanguageHint, (int)SpokenLanguageHint.Auto);
            var languageHint = Enum.IsDefined(typeof(SpokenLanguageHint), langRaw)
                ? (SpokenLanguageHint)langRaw
                : SpokenLanguageHint.Auto;

            var presetRaw = _preferences.GetInt(KeyPerformancePreset, (int)PerformancePreset.Balanced);
            var preset = Enum.IsDefined(typeof(PerformancePreset), presetRaw)
                ? (PerformancePreset)presetRaw
                : PerformancePreset.Balanced;

            var showSoundEvents = _preferences.GetBoolean(KeyShowSoundEventLabels, true);
            var maskProfanity = _preferences.GetBoolean(KeyMaskProfanity, false);
            var glossaryText = _preferences.GetString(KeyGlossaryText, string.Empty) ?? string.Empty;
            var autoFallbackToMic = _preferences.GetBoolean(KeyAutoFallbackToMicrophone, true);
            var micSpeakerBoost = _preferences.GetBoolean(KeyMicrophoneSpeakerBoost, true);

            return new SubtitleRuntimePreferences(
                AudioSource: audioSource,
                LanguageHint: languageHint,
                Preset: preset,
                ShowSoundEventLabels: showSoundEvents,
                MaskProfanity: maskProfanity,
                GlossaryText: glossaryText,
                AutoFallbackToMicrophone: autoFallbackToMic,
                MicrophoneSpeakerBoost: micSpeakerBoost);
        }
    }

    public void SaveRuntimePreferences(SubtitleRuntimePreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        lock (_lock)
        {
            using var editor = _preferences.Edit();
            if (editor is null)
            {
                return;
            }

            editor.PutInt(KeyAudioSource, (int)preferences.AudioSource);
            editor.PutInt(KeyLanguageHint, (int)preferences.LanguageHint);
            editor.PutInt(KeyPerformancePreset, (int)preferences.Preset);
            editor.PutBoolean(KeyShowSoundEventLabels, preferences.ShowSoundEventLabels);
            editor.PutBoolean(KeyMaskProfanity, preferences.MaskProfanity);
            editor.PutString(KeyGlossaryText, preferences.GlossaryText ?? string.Empty);
            editor.PutBoolean(KeyAutoFallbackToMicrophone, preferences.AutoFallbackToMicrophone);
            editor.PutBoolean(KeyMicrophoneSpeakerBoost, preferences.MicrophoneSpeakerBoost);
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

            if (category.SupportsVad())
            {
                PutOrRemove(editor, KeyActiveVadModelId, modelId);
            }

            if (category.SupportsStt())
            {
                PutOrRemove(editor, KeyActiveSttModelId, modelId);
            }

            if (category.SupportsTranslation())
            {
                PutOrRemove(editor, KeyActiveMtModelId, modelId);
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
