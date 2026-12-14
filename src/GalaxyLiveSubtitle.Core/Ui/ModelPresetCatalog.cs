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
/// Curated task-oriented model bundles eliminating 14-model decision fatigue
/// (Kocielnik et al. CHI '19 expectation setting + Amershi et al. CHI '19 G2/G11).
/// </summary>
public static class ModelPresetCatalog
{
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
            Id: KoreanReelsBestId,
            Title: "한국어 릴스·쇼츠 최적",
            BadgeText: "추천",
            Summary: "Whisper Large-v3 Turbo + HY-MT 1.5 Q6_K · 강한 배경음악·빠른 구어체 최고 정확도",
            RationaleHint: "추천 이유: 릴스·쇼츠 BGM 환경과 한·영·일·중 다국어 번역 품질의 균형이 가장 우수합니다.",
            LimitationHint: "참고: 약 2.3 GB 저장공간이 필요하며 구형 기기에서는 발열이 다소 생길 수 있습니다.",
            ModelIds: ["silero-vad-int8", "whisper-large-v3-turbo-int8", "hy-mt1.5-1.8b-q6_k"]),
        new(
            Id: UltraFastLiteId,
            Title: "초고속·초경량 (저지연)",
            BadgeText: "저발열",
            Summary: "SenseVoice INT8 + Qwen 3.5 0.8B · ~712 MB 초경량, 즉각적인 반응과 배터리 절약",
            RationaleHint: "추천 이유: 용량이 작고 지연이 가장 짧아 장시간 유튜브·강의 시청에 적합합니다.",
            LimitationHint: "참고: 배경음악이 매우 큰 영상에서는 대형 Whisper 모델 대비 오인식이 늘 수 있습니다.",
            ModelIds: ["silero-vad-int8", "sense-voice-small-int8-20240717", "qwen3.5-0.8b-q4_0"]),
        new(
            Id: KakaoKananaKoId,
            Title: "카카오 최신 한·영 구어체 특화",
            BadgeText: "NEW",
            Summary: "Whisper Large-v3 Turbo + Kakao Kanana-2-o 1.3B Q8_0 · 자연스러운 한국어 번역",
            RationaleHint: "추천 이유: 카카오 2026-12 공개 Kanana-2-o 텍스트 디코더로 영어→한국어 말투가 가장 자연스럽습니다.",
            LimitationHint: "참고: Kanana-2-o는 한국어·영어에 최적화되어 있으며 일본어·중국어 영상은 HY-MT 1.5가 유리합니다.",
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
