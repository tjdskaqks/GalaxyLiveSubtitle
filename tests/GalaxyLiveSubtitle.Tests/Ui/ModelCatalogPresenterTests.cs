using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Ui;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Ui;

public sealed class ModelCatalogPresenterTests
{
    private static readonly ModelDescriptor VadDescriptor = new(
        Id: "silero-vad-v5",
        DisplayName: "Silero VAD v5",
        Category: ModelCategory.Vad,
        EngineType: ModelEngineType.SherpaOnnx,
        Version: "5.0.0",
        DownloadUrl: "https://example.com/silero_vad.onnx",
        FileName: "silero_vad.onnx",
        FileSizeBytes: 2_000_000,
        Sha256: "aaaa");

    private static readonly ModelDescriptor SttDescriptor = new(
        Id: "sense-voice-small",
        DisplayName: "SenseVoice Small",
        Category: ModelCategory.Stt,
        EngineType: ModelEngineType.SherpaOnnx,
        Version: "20240717",
        DownloadUrl: "https://example.com/model.int8.onnx",
        FileName: "model.int8.onnx",
        FileSizeBytes: 239_000_000,
        Sha256: "bbbb",
        CompanionFiles:
        [
            new CompanionFileDescriptor("tokens.txt", "https://example.com/tokens.txt", 300_000, "cccc")
        ]);

    private static readonly ModelDescriptor MtPrimaryDescriptor = new(
        Id: "hy-mt1.5-1.8b-q4_k_m",
        DisplayName: "HY-MT 1.5 1.8B",
        Category: ModelCategory.Mt,
        EngineType: ModelEngineType.LlamaCpp,
        Version: "1.5.0",
        DownloadUrl: "https://example.com/hy-mt.gguf",
        FileName: "hy-mt.gguf",
        FileSizeBytes: 1_185_000_000,
        Sha256: "dddd",
        RecommendedGpuLayerCount: 28);

    private static readonly ModelDescriptor MtBackupDescriptor = new(
        Id: "qwen2.5-1.5b-q4_k_m",
        DisplayName: "Qwen 2.5 1.5B",
        Category: ModelCategory.Mt,
        EngineType: ModelEngineType.LlamaCpp,
        Version: "2.5.0",
        DownloadUrl: "https://example.com/qwen.gguf",
        FileName: "qwen.gguf",
        FileSizeBytes: 1_117_000_000,
        Sha256: "eeee",
        RecommendedGpuLayerCount: 28);

    private static InstalledModelRecord CreateInstalled(ModelDescriptor descriptor, string? overrideVersion = null)
        => new(
            ModelId: descriptor.Id,
            Category: descriptor.Category,
            EngineType: descriptor.EngineType,
            Version: overrideVersion ?? descriptor.Version,
            PrimaryFilePath: $"/models/{descriptor.Id}/{overrideVersion ?? descriptor.Version}/{descriptor.FileName}",
            CompanionFilePaths: new Dictionary<string, string>(),
            InstalledAtUtc: DateTimeOffset.UtcNow,
            TotalSizeBytes: descriptor.TotalRequiredBytes,
            ImportedViaSaf: false);

    [Fact]
    public void BuildCards_NotInstalledModel_EnablesDownloadAndSafImportOnly()
    {
        var cards = ModelCatalogPresenter.BuildCards(
            catalogModels: [SttDescriptor],
            installedModels: [],
            activeSelection: ActiveModelSelection.Empty);

        var card = Assert.Single(cards);
        Assert.Equal(ModelInstallStatus.NotInstalled, card.Status);
        Assert.True(card.CanDownload);
        Assert.True(card.CanImportSaf);
        Assert.False(card.CanActivateHotSwap);
        Assert.False(card.CanDelete);
        Assert.True(card.RequiresCompanionFiles);
        Assert.Equal("미설치", card.StatusBadgeText);
    }

    [Fact]
    public void BuildCards_DownloadingModel_DisablesAllMutatingButtonsAndExposesProgress()
    {
        var progress = new DownloadProgress(
            SttDescriptor.Id,
            SttDescriptor.FileName,
            BytesReceived: 120_000_000,
            TotalBytes: 240_000_000,
            Percentage: 50.0,
            Phase: DownloadPhase.Downloading);

        var cards = ModelCatalogPresenter.BuildCards(
            catalogModels: [SttDescriptor],
            installedModels: [],
            activeSelection: ActiveModelSelection.Empty,
            activeDownloads: new Dictionary<string, DownloadProgress> { [SttDescriptor.Id] = progress });

        var card = Assert.Single(cards);
        Assert.Equal(ModelInstallStatus.Downloading, card.Status);
        Assert.Equal(progress, card.ActiveProgress);
        Assert.False(card.CanDownload);
        Assert.False(card.CanImportSaf);
        Assert.False(card.CanActivateHotSwap);
        Assert.False(card.CanDelete);
        Assert.Equal("다운로드 중", card.StatusBadgeText);
    }

    [Fact]
    public void BuildCards_InstalledInactiveModel_EnablesHotSwapAndDelete()
    {
        var installed = CreateInstalled(MtBackupDescriptor);

        var cards = ModelCatalogPresenter.BuildCards(
            catalogModels: [MtPrimaryDescriptor, MtBackupDescriptor],
            installedModels: [CreateInstalled(MtPrimaryDescriptor), installed],
            activeSelection: new ActiveModelSelection(null, null, MtPrimaryDescriptor.Id),
            isPipelineRunning: true);

        var activeCard = Assert.Single(cards, c => c.Descriptor.Id == MtPrimaryDescriptor.Id);
        var inactiveCard = Assert.Single(cards, c => c.Descriptor.Id == MtBackupDescriptor.Id);

        Assert.Equal(ModelInstallStatus.Active, activeCard.Status);
        Assert.False(activeCard.CanDownload);
        Assert.False(activeCard.CanImportSaf);
        Assert.False(activeCard.CanActivateHotSwap);
        Assert.False(activeCard.CanDelete);
        Assert.Equal("활성 모델", activeCard.StatusBadgeText);

        Assert.Equal(ModelInstallStatus.Installed, inactiveCard.Status);
        Assert.False(inactiveCard.CanDownload);
        Assert.False(inactiveCard.CanImportSaf);
        Assert.True(inactiveCard.CanActivateHotSwap);
        Assert.True(inactiveCard.CanDelete);
        Assert.Equal("설치됨", inactiveCard.StatusBadgeText);
    }

    [Fact]
    public void BuildCards_OrdersByCategoryVadThenSttThenMt()
    {
        var cards = ModelCatalogPresenter.BuildCards(
            catalogModels: [MtPrimaryDescriptor, VadDescriptor, SttDescriptor],
            installedModels: [],
            activeSelection: ActiveModelSelection.Empty);

        Assert.Collection(
            cards,
            c => Assert.Equal(ModelCategory.Vad, c.Descriptor.Category),
            c => Assert.Equal(ModelCategory.Stt, c.Descriptor.Category),
            c => Assert.Equal(ModelCategory.Mt, c.Descriptor.Category));
    }

    [Fact]
    public void BuildCards_CompletedProgressEntry_DoesNotKeepCardInDownloadingState()
    {
        var completedProgress = new DownloadProgress(
            VadDescriptor.Id,
            VadDescriptor.FileName,
            VadDescriptor.FileSizeBytes,
            VadDescriptor.FileSizeBytes,
            100.0,
            DownloadPhase.Completed);

        var cards = ModelCatalogPresenter.BuildCards(
            catalogModels: [VadDescriptor],
            installedModels: [CreateInstalled(VadDescriptor)],
            activeSelection: new ActiveModelSelection(VadDescriptor.Id, null, null),
            activeDownloads: new Dictionary<string, DownloadProgress> { [VadDescriptor.Id] = completedProgress });

        var card = Assert.Single(cards);
        Assert.Equal(ModelInstallStatus.Active, card.Status);
        Assert.Null(card.ActiveProgress);
    }

    [Fact]
    public void BuildCards_OlderInstalledVersion_AllowsDownloadOrSafUpdateWhileInstalled()
    {
        var olderRecord = CreateInstalled(MtPrimaryDescriptor, overrideVersion: "1.0.0");

        var cards = ModelCatalogPresenter.BuildCards(
            catalogModels: [MtPrimaryDescriptor],
            installedModels: [olderRecord],
            activeSelection: ActiveModelSelection.Empty);

        var card = Assert.Single(cards);
        Assert.Equal(ModelInstallStatus.Installed, card.Status);
        Assert.True(card.CanDownload);
        Assert.True(card.CanImportSaf);
        Assert.True(card.CanActivateHotSwap);
        Assert.True(card.CanDelete);
    }

    [Fact]
    public void HasRequiredModelsInstalled_RequiresVadSttAndTranslationByDefault()
    {
        var vad = CreateInstalled(VadDescriptor);
        var stt = CreateInstalled(SttDescriptor);
        var mt = CreateInstalled(MtPrimaryDescriptor);

        Assert.False(ModelCatalogPresenter.HasRequiredModelsInstalled([]));
        Assert.False(ModelCatalogPresenter.HasRequiredModelsInstalled([vad]));
        Assert.False(ModelCatalogPresenter.HasRequiredModelsInstalled([vad, stt]));
        Assert.True(ModelCatalogPresenter.HasRequiredModelsInstalled([vad, stt], requireTranslationModel: false));
        Assert.True(ModelCatalogPresenter.HasRequiredModelsInstalled([vad, stt, mt]));

        var omniDescriptor = new ModelDescriptor(
            Id: "omni-e2e-v1",
            DisplayName: "Omni E2E",
            Category: ModelCategory.Omni,
            EngineType: ModelEngineType.LlamaCpp,
            Version: "1.0.0",
            DownloadUrl: "https://example.com/omni.gguf",
            FileName: "omni.gguf",
            FileSizeBytes: 900_000_000,
            Sha256: "ffff");
        var omniInstalled = CreateInstalled(omniDescriptor);

        Assert.True(ModelCatalogPresenter.HasRequiredModelsInstalled([vad, omniInstalled]));

        var omniCards = ModelCatalogPresenter.BuildCards(
            catalogModels: [omniDescriptor],
            installedModels: [omniInstalled],
            activeSelection: new ActiveModelSelection(null, omniDescriptor.Id, null),
            isPipelineRunning: true);
        var omniCard = Assert.Single(omniCards);
        Assert.Equal(ModelInstallStatus.Active, omniCard.Status);
        Assert.False(omniCard.CanDelete);
    }

    [Fact]
    public void BuildCards_ActiveModel_AllowsDeletionWhenPipelineIsStopped()
    {
        var cards = ModelCatalogPresenter.BuildCards(
            catalogModels: [MtPrimaryDescriptor],
            installedModels: [CreateInstalled(MtPrimaryDescriptor)],
            activeSelection: new ActiveModelSelection(null, null, MtPrimaryDescriptor.Id),
            isPipelineRunning: false);

        var activeCard = Assert.Single(cards);
        Assert.Equal(ModelInstallStatus.Active, activeCard.Status);
        Assert.True(activeCard.CanDelete);
    }
}
