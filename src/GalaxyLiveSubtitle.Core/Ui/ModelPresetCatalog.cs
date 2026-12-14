using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Ui;

public sealed record ModelScenarioPreset(
    string Id,
    string Title,
    string BadgeText,
    string Summary,
    string RationaleHint,
    string LimitationHint,
    IReadOnlyList<ModelDescriptor> Models,
    IReadOnlyList<ModelDescriptor> MissingModels,
    long TotalRequiredBytes,
    long MissingBytes,
    bool IsFullyInstalled,
    bool IsFullyActive);

/// <summary>
/// Curated task-oriented model bundles eliminating 20-model decision fatigue
/// (Kocielnik et al. CHI '19 expectation setting + Amershi et al. CHI '19 G2/G11).
/// </summary>
public static class ModelPresetCatalog
{
    public const string JapaneseSecretModeBestId = "japanese-secret-mode-best";
    public const string JapaneseLiteFastId = "japanese-lite-fast";
    public const string KoreanReelsBestId = "korean-reels-best";
    public const string UltraFastLiteId = "ultra-fast-lite";
    public const string KakaoKananaKoId = "kakao-kanana-ko";

    private sealed record PresetBlueprint(
        string Id,
        string Title,
        string BadgeText,
        string Summary,
        string RationaleHint,
        string LimitationHint,
        string[] ModelIds);

    private static readonly PresetBlueprint[] Blueprints =
    [
        new(
            Id: JapaneseSecretModeBestId,
            Title: "🇯🇵 일본어 영상·애니·비밀모드 최상위",
            BadgeText: "일어 추천",
            Summary: "Haas-ja v1.0 (CER 4.78%) + Tencent Hy-MT 3 1.8B Q8_0 · 2026 최신 일본어 전용 STT + 3세대 일→한 번역",
            RationaleHint: "추천 이유: 일본어 전용 Haas-ja와 2026 최신 3세대 Hy-MT 3 조합으로 애니·브이로그·삼성 브라우저 비밀모드 일본어 영상에서 가장 정확합니다.",
            LimitationHint: "참고: 약 2.42 GB 저장공간이 필요하며 일본어 전용 STT이므로 한국어·영어 영상 시청 시에는 '한국어 릴스' 또는 '초고속' 조합으로 교체하세요.",
            ModelIds: ["silero-vad-int8", "haas-ja-v1.0-int8", "hy-mt3-1.8b-q8_0"]),
        new(
            Id: JapaneseLiteFastId,
            Title: "🇯🇵 일본어 초경량·장시간 저발열",
            BadgeText: "일어 경량",
            Summary: "ReazonSpeech k2 v2 JA-EN (70MB) + Hy-MT 3 1.8B Q4_K_M · ~1.33 GB 저발열·초저지연 일본어 시청",
            RationaleHint: "추천 이유: 70 MB 초경량 일본어·외래어 전용 STT와 Hy-MT 3 Q4_K_M 조합으로 장시간 비밀모드 시청 시 발열과 배터리 소모를 크게 줄입니다.",
            LimitationHint: "참고: 배경음악(BGM)이나 효과음이 매우 큰 영상에서는 Haas-ja v1.0 또는 Whisper Large-v3 Turbo가 더 정확합니다.",
            ModelIds: ["silero-vad-int8", "reazonspeech-k2-v2-ja-en-int8", "hy-mt3-1.8b-q4_k_m"]),
        new(
            Id: KoreanReelsBestId,
            Title: "한국어 릴스·쇼츠·다국어 범용 최적",
            BadgeText: "범용 추천",
            Summary: "Whisper Large-v3 Turbo + HY-MT 1.5 Q6_K · 강한 배경음악·빠른 구어체 최고 정확도",
            RationaleHint: "추천 이유: 릴스·쇼츠 BGM 환경과 한·영·일·중 다국어 번역 품질의 균형이 가장 우수합니다.",
            LimitationHint: "참고: 약 2.3 GB 저장공간이 필요하며 구형 기기에서는 발열이 다소 생길 수 있습니다.",
            ModelIds: ["silero-vad-int8", "whisper-large-v3-turbo-int8", "hy-mt1.5-1.8b-q6_k"]),
        new(
            Id: UltraFastLiteId,
            Title: "초고속·초경량 (한·영·일·중 저지연)",
            BadgeText: "저발열",
            Summary: "SenseVoice INT8 + Qwen 3.5 0.8B · ~712 MB 초경량, 즉각적인 반응과 배터리 절약",
            RationaleHint: "추천 이유: 용량이 작고 지연이 가장 짧아 장시간 유튜브·강의·현장 통역에 적합합니다.",
            LimitationHint: "참고: 배경음악이 매우 큰 영상에서는 대형 Whisper 모델 대비 오인식이 늘 수 있습니다.",
            ModelIds: ["silero-vad-int8", "sense-voice-small-int8-20240717", "qwen3.5-0.8b-q4_0"]),
        new(
            Id: KakaoKananaKoId,
            Title: "카카오 최신 한·영 구어체 특화",
            BadgeText: "한·영",
            Summary: "Whisper Large-v3 Turbo + Kakao Kanana-2-o 1.3B Q8_0 · 자연스러운 한국어 번역",
            RationaleHint: "추천 이유: 카카오 2026-12 공개 Kanana-2-o 텍스트 디코더로 영어→한국어 말투가 가장 자연스럽습니다.",
            LimitationHint: "참고: Kanana-2-o는 한국어·영어에 최적화되어 있으며 일본어·중국어 영상은 Hy-MT 3가 유리합니다.",
            ModelIds: ["silero-vad-int8", "whisper-large-v3-turbo-int8", "kanana-2-o-1.3b-q8_0"])
    ];

    public static IReadOnlyList<ModelScenarioPreset> BuildPresets(
        IReadOnlyList<ModelDescriptor> catalogModels,
        IReadOnlyList<InstalledModelRecord> installedModels,
        ActiveModelSelection activeSelection)
    {
        ArgumentNullException.ThrowIfNull(catalogModels);
        ArgumentNullException.ThrowIfNull(installedModels);
        ArgumentNullException.ThrowIfNull(activeSelection);

        var catalogById = catalogModels.ToDictionary(static m => m.Id, StringComparer.OrdinalIgnoreCase);
        var installedById = installedModels
            .GroupBy(static r => r.ModelId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);

        var results = new List<ModelScenarioPreset>(Blueprints.Length);
        foreach (var bp in Blueprints)
        {
            var models = new List<ModelDescriptor>(bp.ModelIds.Length);
            foreach (var id in bp.ModelIds)
            {
                if (catalogById.TryGetValue(id, out var descriptor))
                {
                    models.Add(descriptor);
                }
            }

            if (models.Count == 0)
            {
                continue;
            }

            var missing = models
                .Where(m => !installedById.ContainsKey(m.Id))
                .ToList();

            var totalBytes = models.Sum(static m => m.TotalRequiredBytes);
            var missingBytes = missing.Sum(static m => m.TotalRequiredBytes);
            var isFullyInstalled = missing.Count == 0;
            var isFullyActive = isFullyInstalled && models.All(m => IsActiveModel(m, activeSelection));

            results.Add(new ModelScenarioPreset(
                Id: bp.Id,
                Title: bp.Title,
                BadgeText: bp.BadgeText,
                Summary: bp.Summary,
                RationaleHint: bp.RationaleHint,
                LimitationHint: bp.LimitationHint,
                Models: models,
                MissingModels: missing,
                TotalRequiredBytes: totalBytes,
                MissingBytes: missingBytes,
                IsFullyInstalled: isFullyInstalled,
                IsFullyActive: isFullyActive));
        }

        return results;
    }

    private static bool IsActiveModel(ModelDescriptor descriptor, ActiveModelSelection active)
    {
        var category = descriptor.Category;
        return (category.SupportsVad() && string.Equals(active.ActiveVadModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase))
               || (category.SupportsStt() && string.Equals(active.ActiveSttModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase))
               || (category.SupportsTranslation() && string.Equals(active.ActiveTranslationModelId, descriptor.Id, StringComparison.OrdinalIgnoreCase));
    }
}
