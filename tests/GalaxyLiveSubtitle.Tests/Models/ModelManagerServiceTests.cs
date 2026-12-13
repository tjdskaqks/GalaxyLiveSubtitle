using System.Collections.Concurrent;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Models;

public sealed class ModelManagerServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"gls-facade-test-{Guid.NewGuid():N}");

    public ModelManagerServiceTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task EndToEnd_DownloadActivateGuardDeletionAndCleanupObsolete()
    {
        var v1Bytes = ModelDownloadManagerTests.CreateDeterministicPayload(4096, seed: 101);
        var v2Bytes = ModelDownloadManagerTests.CreateDeterministicPayload(4096, seed: 102);

        var descV1 = new ModelDescriptor(
            Id: "hy-mt-local",
            DisplayName: "HY-MT Local",
            Category: ModelCategory.Mt,
            EngineType: ModelEngineType.LlamaCpp,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/hy-v1.gguf",
            FileName: "hy.gguf",
            FileSizeBytes: v1Bytes.Length,
            Sha256: ModelDownloadManagerTests.ComputeSha256(v1Bytes),
            PromptTemplate: "Translate: {source_text}");

        var descV2 = descV1 with
        {
            Version = "2.0.0",
            DownloadUrl = "https://cdn.example.com/hy-v2.gguf",
            Sha256 = ModelDownloadManagerTests.ComputeSha256(v2Bytes)
        };

        using var httpClient = new HttpClient(new ModelDownloadManagerTests.RouteHttpHandler(new Dictionary<string, byte[]>
        {
            [descV1.DownloadUrl] = v1Bytes,
            [descV2.DownloadUrl] = v2Bytes
        }));

        var timeline = new ConcurrentQueue<string>();
        var gate = new EngineHotSwapCoordinatorTests.RecordingGate(timeline);
        var factory = new EngineHotSwapCoordinatorTests.RecordingEngineFactory(timeline);
        var safSource = new SafModelImporterTests.DictionarySafStreamSource(new Dictionary<string, byte[]>());
        var diskProbe = new ModelDownloadManagerTests.StubDiskSpaceProbe(50_000_000);

        using var manager = new ModelManagerService(
            modelsRootDirectory: _root,
            httpClient: httpClient,
            diskSpaceProbe: diskProbe,
            safStreamSource: safSource,
            engineFactory: factory,
            pipelineGate: gate);

        var rec1 = await manager.DownloadModelAsync(descV1);
        await manager.ActivateModelAsync(rec1, descV1);

        Assert.Equal("hy-mt-local", manager.HotSwap.ActiveTranslationModelId);

        // Active model cannot be deleted
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            manager.DeleteModelVersionAsync(descV1.Id, descV1.Version));

        // Download v2, hot-swap to v2, then clean up v1
        var rec2 = await manager.DownloadModelAsync(descV2);
        await manager.ActivateModelAsync(rec2, descV2);

        var reclaimed = await manager.CleanupObsoleteVersionsAsync(descV2.Id, keepVersion: descV2.Version);
        Assert.Equal(v1Bytes.Length, reclaimed);

        var installed = await manager.GetInstalledModelsAsync();
        var single = Assert.Single(installed);
        Assert.Equal("2.0.0", single.Version);
    }

    [Fact]
    public async Task EndToEnd_ImportFromSafAndActivateSttModel()
    {
        var sttBytes = ModelDownloadManagerTests.CreateDeterministicPayload(8192, seed: 202);
        var desc = new ModelDescriptor(
            Id: "knox-stt",
            DisplayName: "Knox STT",
            Category: ModelCategory.Stt,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/knox.onnx",
            FileName: "knox.onnx",
            FileSizeBytes: sttBytes.Length,
            Sha256: ModelDownloadManagerTests.ComputeSha256(sttBytes));

        using var httpClient = new HttpClient(new ModelDownloadManagerTests.RouteHttpHandler(new Dictionary<string, byte[]>()));
        var timeline = new ConcurrentQueue<string>();
        var gate = new EngineHotSwapCoordinatorTests.RecordingGate(timeline);
        var factory = new EngineHotSwapCoordinatorTests.RecordingEngineFactory(timeline);
        var safSource = new SafModelImporterTests.DictionarySafStreamSource(new Dictionary<string, byte[]>
        {
            ["content://knox/knox.onnx"] = sttBytes
        });

        using var manager = new ModelManagerService(
            modelsRootDirectory: _root,
            httpClient: httpClient,
            diskSpaceProbe: new ModelDownloadManagerTests.StubDiskSpaceProbe(50_000_000),
            safStreamSource: safSource,
            engineFactory: factory,
            pipelineGate: gate);

        var rec = await manager.ImportModelFromSafAsync(desc, "content://knox/knox.onnx");
        Assert.True(rec.ImportedViaSaf);

        await manager.ActivateModelAsync(rec, desc);
        Assert.Equal("knox-stt", manager.HotSwap.ActiveSttModelId);
    }
}
