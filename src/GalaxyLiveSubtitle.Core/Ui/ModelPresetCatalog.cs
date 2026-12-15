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
            BadgeText: "일본어 최상",
            Summary: "일본어 애니·웹영상 최고 정확도와 자연스러운 3세대 한국어 번역 (Haas-ja v1.0 + Hy-MT 3)",
            RationaleHint: "추천 이유: 일본어 전용 인식 엔진과 3세대 일→한 번역 조합으로 애니·브이로그·비밀모드 일본어 영상에서 가장 정확해요.",
            LimitationHint: "참고: 약 2.42 GB 저장공간이 필요하며 일본어 전용이므로 한국어·영어 영상 시청 시에는 '범용 추천' 조합으로 전환해 주세요.",
            ModelIds: ["silero-vad-int8", "haas-ja-v1.0-int8", "hy-mt3-1.8b-q8_0"]),
        new(
            Id: JapaneseLiteFastId,
            Title: "🇯🇵 일본어 초경량·장시간 저발열",
            BadgeText: "일본어 저발열",
            Summary: "용량 절반(1.33 GB)으로 발열과 지연을 줄인 장시간 일본어 시청 조합 (ReazonSpeech + Hy-MT 3)",
            RationaleHint: "추천 이유: 70 MB 초경량 일본어·외래어 인식 엔진으로 장시간 시청 시 발열과 배터리 소모를 크게 낮춰 줘요.",
            LimitationHint: "참고: 배경음악이나 효과음이 매우 큰 영상에서는 '일본어 최상' 또는 '범용 추천' 조합이 더 정확해요.",
            ModelIds: ["silero-vad-int8", "reazonspeech-k2-v2-ja-en-int8", "hy-mt3-1.8b-q4_k_m"]),
        new(
            Id: KoreanReelsBestId,
            Title: "한국어 릴스·쇼츠·다국어 범용 최적",
            BadgeText: "기본 추천",
            Summary: "한·영·일·중 모두 정확하고 배경음악이 큰 릴스·유튜브에 가장 무난해요 (Whisper Turbo + HY-MT 1.5)",
            RationaleHint: "추천 이유: 빠른 구어체·강한 배경음악 환경과 다국어 번역 품질의 균형이 가장 뛰어나 처음 설치하기 좋아요.",
            LimitationHint: "참고: 약 2.3 GB 저장공간이 필요하며 구형 기기에서는 장시간 사용 시 발열이 생길 수 있어요.",
            ModelIds: ["silero-vad-int8", "whisper-large-v3-turbo-int8", "hy-mt1.5-1.8b-q6_k"]),
        new(
            Id: UltraFastLiteId,
            Title: "초고속·초경량 빠른 시작 (712 MB)",
            BadgeText: "빠른 시작",
            Summary: "가장 빨리 설치되고 발열·배터리 부담이 적은 한·영·일·중 저지연 조합 (SenseVoice + Qwen 3.5)",
            RationaleHint: "추천 이유: 용량이 작고 반응이 가장 빨라 첫 체험이나 장시간 유튜브·강의·현장 통역에 알맞아요.",
            LimitationHint: "참고: 배경음악이 매우 큰 영상에서는 대형 Whisper 조합 대비 오인식이 다소 늘 수 있어요.",
            ModelIds: ["silero-vad-int8", "sense-voice-small-int8-20240717", "qwen3.5-0.8b-q4_0"]),
        new(
            Id: KakaoKananaKoId,
            Title: "카카오 최신 영어→한국어 구어체 특화",
            BadgeText: "영어→한국어",
            Summary: "영어 유튜브·인터뷰에서 번역투 없는 자연스러운 한국어 말투 (Whisper Turbo + Kanana-2-o 1.3B)",
            RationaleHint: "추천 이유: 카카오가 공개한 Kanana-2-o 모델로 영어→한국어 회화 표현이 가장 자연스러워요.",
            LimitationHint: "참고: 한국어·영어에 특화되어 있어 일본어·중국어 영상은 Hy-MT 3 조합이 더 유리해요.",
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
