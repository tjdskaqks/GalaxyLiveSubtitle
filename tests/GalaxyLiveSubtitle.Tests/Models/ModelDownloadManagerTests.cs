using System.Net;
using System.Text;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using GalaxyLiveSubtitle.Tests.TestSupport;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Models;

public sealed class ModelDownloadManagerTests : IDisposable
{
    private readonly TempDirectoryFixture _tempDir = new("gls-dl-test");
    private string _modelsRoot => _tempDir.Path;

    public void Dispose() => _tempDir.Dispose();

    [Fact]
    public async Task DownloadModelAsync_PrimaryAndCompanion_StreamsVerifiesMovesAtomicallyAndRegisters()
    {
        var primaryBytes = TestModelFixtures.CreateDeterministicPayload(200_000, seed: 42); // > 80KB buffer (multiple chunks)
        var companionBytes = Encoding.UTF8.GetBytes("0 <blk>\n1 a\n2 b\n");

        var descriptor = new ModelDescriptor(
            Id: "sense-voice-test",
            DisplayName: "SenseVoice Test",
            Category: ModelCategory.Stt,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "20240717",
            DownloadUrl: "https://cdn.example.com/model.int8.onnx",
            FileName: "model.int8.onnx",
            FileSizeBytes: primaryBytes.Length,
            Sha256: TestModelFixtures.ComputeSha256(primaryBytes),
            CompanionFiles:
            [
                new CompanionFileDescriptor(
                    FileName: "tokens.txt",
                    DownloadUrl: "https://cdn.example.com/tokens.txt",
                    FileSizeBytes: companionBytes.Length,
                    Sha256: TestModelFixtures.ComputeSha256(companionBytes))
            ]);

        var routes = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [descriptor.DownloadUrl] = primaryBytes,
            [descriptor.CompanionFiles[0].DownloadUrl] = companionBytes
        };

        using var httpClient = new HttpClient(StubHttpMessageHandler.FromRoutes(routes));
        var probe = new TestModelFixtures.StubDiskSpaceProbe(availableBytes: 10_000_000);
        var registry = new InstalledModelRegistry(_modelsRoot);
        var downloader = new ModelDownloadManager(_modelsRoot, httpClient, probe, registry);

        var reported = new List<DownloadProgress>();
        var progress = new TestModelFixtures.SyncProgress<DownloadProgress>(reported.Add);

        var record = await downloader.DownloadModelAsync(descriptor, progress);

        Assert.Equal("sense-voice-test", record.ModelId);
        Assert.Equal("20240717", record.Version);
        Assert.False(record.ImportedViaSaf);
        Assert.True(File.Exists(record.PrimaryFilePath));
        Assert.Equal(primaryBytes, await File.ReadAllBytesAsync(record.PrimaryFilePath));
        Assert.True(record.CompanionFilePaths.TryGetValue("tokens.txt", out var tokensPath));
        Assert.True(File.Exists(tokensPath));
        Assert.Equal(companionBytes, await File.ReadAllBytesAsync(tokensPath));
        Assert.Equal(primaryBytes.Length + companionBytes.Length, record.TotalSizeBytes);

        // No stray .tmp files anywhere under models root
        Assert.Empty(Directory.GetFiles(_modelsRoot, "*.tmp", SearchOption.AllDirectories));

        // Progress phases reported in lifecycle order
        Assert.Contains(reported, p => p.Phase == DownloadPhase.CheckingStorage);
        Assert.Contains(reported, p => p.Phase == DownloadPhase.Downloading);
        Assert.Contains(reported, p => p.Phase == DownloadPhase.VerifyingHash);
        Assert.Contains(reported, p => p.Phase == DownloadPhase.MovingAtomically);
        Assert.Equal(DownloadPhase.Completed, reported[^1].Phase);
        Assert.Equal(100.0, reported[^1].Percentage);

        // Registry persisted atomically to disk and readable from fresh instance
        var freshRegistry = new InstalledModelRegistry(_modelsRoot);
        var persisted = await freshRegistry.GetAllAsync();
        var item = Assert.Single(persisted);
        Assert.Equal(record.ModelId, item.ModelId);
        Assert.Equal(record.PrimaryFilePath, item.PrimaryFilePath);
    }

    [Fact]
    public async Task DownloadModelAsync_InsufficientStorage_ThrowsBeforeAnyHttpCall()
    {
        var descriptor = new ModelDescriptor(
            Id: "big-mt",
            DisplayName: "Big MT",
            Category: ModelCategory.Mt,
            EngineType: ModelEngineType.LlamaCpp,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/big.gguf",
            FileName: "big.gguf",
            FileSizeBytes: 1_000_000,
            Sha256: new string('a', 64),
            PromptTemplate: "{source_text}");

        var httpCalled = false;
        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
        {
            httpCalled = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }));

        // Margin is 1.1x => 1,100,000 bytes required; provide 1,099,999
        var probe = new TestModelFixtures.StubDiskSpaceProbe(availableBytes: 1_099_999);
        var downloader = new ModelDownloadManager(_modelsRoot, httpClient, probe, new InstalledModelRegistry(_modelsRoot));

        await Assert.ThrowsAsync<InsufficientStorageException>(() => downloader.DownloadModelAsync(descriptor));
        Assert.False(httpCalled);
    }

    [Fact]
    public async Task DownloadModelAsync_PrimaryHashMismatch_DeletesTempAndPreservesExistingFile()
    {
        var validPayload = TestModelFixtures.CreateDeterministicPayload(4096, seed: 1);
        var tamperedPayload = TestModelFixtures.CreateDeterministicPayload(4096, seed: 2);

        var descriptor = new ModelDescriptor(
            Id: "vad-v5",
            DisplayName: "VAD v5",
            Category: ModelCategory.Vad,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "5.0.0",
            DownloadUrl: "https://cdn.example.com/silero.onnx",
            FileName: "silero.onnx",
            FileSizeBytes: validPayload.Length,
            Sha256: TestModelFixtures.ComputeSha256(validPayload));

        var versionDir = Path.Combine(_modelsRoot, "vad", descriptor.Id, descriptor.Version);
        Directory.CreateDirectory(versionDir);
        var existingFinalPath = Path.Combine(versionDir, descriptor.FileName);
        await File.WriteAllBytesAsync(existingFinalPath, validPayload);

        using var httpClient = new HttpClient(StubHttpMessageHandler.FromRoutes(new Dictionary<string, byte[]>
        {
            [descriptor.DownloadUrl] = tamperedPayload
        }));

        var downloader = new ModelDownloadManager(
            _modelsRoot,
            httpClient,
            new TestModelFixtures.StubDiskSpaceProbe(10_000_000),
            new InstalledModelRegistry(_modelsRoot));

        await Assert.ThrowsAsync<ModelIntegrityException>(() => downloader.DownloadModelAsync(descriptor));

        Assert.Equal(validPayload, await File.ReadAllBytesAsync(existingFinalPath));
        Assert.Empty(Directory.GetFiles(_modelsRoot, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DownloadModelAsync_CompanionHashMismatch_LeavesNoFinalOrTempFiles()
    {
        var primaryBytes = TestModelFixtures.CreateDeterministicPayload(2048, seed: 10);
        var expectedCompanion = Encoding.UTF8.GetBytes("good tokens");
        var corruptedCompanion = Encoding.UTF8.GetBytes("bad tokens!");

        var descriptor = new ModelDescriptor(
            Id: "stt-atomic",
            DisplayName: "STT Atomic",
            Category: ModelCategory.Stt,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/stt.onnx",
            FileName: "stt.onnx",
            FileSizeBytes: primaryBytes.Length,
            Sha256: TestModelFixtures.ComputeSha256(primaryBytes),
            CompanionFiles:
            [
                new CompanionFileDescriptor(
                    FileName: "tokens.txt",
                    DownloadUrl: "https://cdn.example.com/tokens.txt",
                    FileSizeBytes: expectedCompanion.Length,
                    Sha256: TestModelFixtures.ComputeSha256(expectedCompanion))
            ]);

        using var httpClient = new HttpClient(StubHttpMessageHandler.FromRoutes(new Dictionary<string, byte[]>
        {
            [descriptor.DownloadUrl] = primaryBytes,
            [descriptor.CompanionFiles[0].DownloadUrl] = corruptedCompanion
        }));

        var registry = new InstalledModelRegistry(_modelsRoot);
        var downloader = new ModelDownloadManager(_modelsRoot, httpClient, new TestModelFixtures.StubDiskSpaceProbe(10_000_000), registry);

        await Assert.ThrowsAsync<ModelIntegrityException>(() => downloader.DownloadModelAsync(descriptor));

        var finalPrimary = Path.Combine(_modelsRoot, "stt", descriptor.Id, descriptor.Version, descriptor.FileName);
        Assert.False(File.Exists(finalPrimary));
        Assert.Empty(Directory.GetFiles(_modelsRoot, "*.tmp", SearchOption.AllDirectories));
        Assert.Empty(await registry.GetAllAsync());
    }

    [Fact]
    public async Task DeleteModelVersionAsync_BlocksActiveModelAndDeletesInactiveModel()
    {
        var payload = TestModelFixtures.CreateDeterministicPayload(1024, seed: 7);
        var descriptor = new ModelDescriptor(
            Id: "vad-guard",
            DisplayName: "VAD Guard",
            Category: ModelCategory.Vad,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/vad.onnx",
            FileName: "vad.onnx",
            FileSizeBytes: payload.Length,
            Sha256: TestModelFixtures.ComputeSha256(payload));

        using var httpClient = new HttpClient(StubHttpMessageHandler.FromRoutes(new Dictionary<string, byte[]>
        {
            [descriptor.DownloadUrl] = payload
        }));

        var registry = new InstalledModelRegistry(_modelsRoot);
        var downloader = new ModelDownloadManager(_modelsRoot, httpClient, new TestModelFixtures.StubDiskSpaceProbe(10_000_000), registry);
        var installed = await downloader.DownloadModelAsync(descriptor);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            downloader.DeleteModelVersionAsync(descriptor.Id, descriptor.Version, isModelActiveGuard: id => id == descriptor.Id));

        Assert.True(File.Exists(installed.PrimaryFilePath));

        var deleted = await downloader.DeleteModelVersionAsync(descriptor.Id, descriptor.Version, isModelActiveGuard: _ => false);

        Assert.True(deleted);
        Assert.False(File.Exists(installed.PrimaryFilePath));
        Assert.Empty(await registry.GetAllAsync());
    }

    [Fact]
    public async Task CleanupObsoleteVersionsAsync_DeletesOldVersionsAndStrayTempsAndReturnsReclaimedBytes()
    {
        var v1Bytes = TestModelFixtures.CreateDeterministicPayload(3000, seed: 11);
        var v2Bytes = TestModelFixtures.CreateDeterministicPayload(5000, seed: 12);

        var v1 = new ModelDescriptor(
            Id: "mt-model",
            DisplayName: "MT Model",
            Category: ModelCategory.Mt,
            EngineType: ModelEngineType.LlamaCpp,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/mt-v1.gguf",
            FileName: "mt.gguf",
            FileSizeBytes: v1Bytes.Length,
            Sha256: TestModelFixtures.ComputeSha256(v1Bytes),
            PromptTemplate: "{source_text}");

        var v2 = v1 with
        {
            Version = "2.0.0",
            DownloadUrl = "https://cdn.example.com/mt-v2.gguf",
            FileSizeBytes = v2Bytes.Length,
            Sha256 = TestModelFixtures.ComputeSha256(v2Bytes)
        };

        using var httpClient = new HttpClient(StubHttpMessageHandler.FromRoutes(new Dictionary<string, byte[]>
        {
            [v1.DownloadUrl] = v1Bytes,
            [v2.DownloadUrl] = v2Bytes
        }));

        var registry = new InstalledModelRegistry(_modelsRoot);
        var downloader = new ModelDownloadManager(_modelsRoot, httpClient, new TestModelFixtures.StubDiskSpaceProbe(10_000_000), registry);

        var rec1 = await downloader.DownloadModelAsync(v1);
        var rec2 = await downloader.DownloadModelAsync(v2);

        // Plant a stray .tmp file in keepVersion directory to ensure cleanup catches it too
        var strayTmp = Path.Combine(Path.GetDirectoryName(rec2.PrimaryFilePath)!, "leftover.tmp");
        await File.WriteAllBytesAsync(strayTmp, new byte[250]);

        var reclaimed = await downloader.CleanupObsoleteVersionsAsync("mt-model", keepVersion: "2.0.0");

        Assert.Equal(v1Bytes.Length + 250, reclaimed);
        Assert.False(File.Exists(rec1.PrimaryFilePath));
        Assert.True(File.Exists(rec2.PrimaryFilePath));
        Assert.False(File.Exists(strayTmp));

        var remaining = await registry.GetAllAsync();
        var only = Assert.Single(remaining);
        Assert.Equal("2.0.0", only.Version);
    }

    [Fact]
    public async Task DownloadModelAsync_CancelledMidStream_DeletesTempFilesAndThrows()
    {
        var payload = TestModelFixtures.CreateDeterministicPayload(250_000, seed: 33);
        var descriptor = new ModelDescriptor(
            Id: "cancel-model",
            DisplayName: "Cancel Model",
            Category: ModelCategory.Vad,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/cancel.onnx",
            FileName: "cancel.onnx",
            FileSizeBytes: payload.Length,
            Sha256: TestModelFixtures.ComputeSha256(payload));

        using var cts = new CancellationTokenSource();
        using var httpClient = new HttpClient(StubHttpMessageHandler.FromRoutes(new Dictionary<string, byte[]>
        {
            [descriptor.DownloadUrl] = payload
        }));

        var registry = new InstalledModelRegistry(_modelsRoot);
        var downloader = new ModelDownloadManager(_modelsRoot, httpClient, new TestModelFixtures.StubDiskSpaceProbe(10_000_000), registry);
        var progress = new TestModelFixtures.SyncProgress<DownloadProgress>(p =>
        {
            if (p.Phase == DownloadPhase.Downloading && p.BytesReceived > 0)
            {
                cts.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            downloader.DownloadModelAsync(descriptor, progress, cts.Token));

        Assert.Empty(Directory.GetFiles(_modelsRoot, "*.tmp", SearchOption.AllDirectories));
        Assert.Empty(await registry.GetAllAsync());
    }

    [Fact]
    public void FileSystemDiskSpaceProbe_ReturnsPositiveBytesForTempDirectory()
    {
        var probe = new FileSystemDiskSpaceProbe();
        var available = probe.GetAvailableFreeSpaceBytes(_modelsRoot);
        Assert.True(available > 0);
    }

    [Fact]
    public void FileSystemDiskSpaceProbe_ResolveDriveProbeTarget_UnixAndroidPath_NeverCollapsesToRoot()
    {
        // Existing Android app files/models path must probe itself directly (not "/")
        var existingTarget = FileSystemDiskSpaceProbe.ResolveDriveProbeTarget(
            "/data/user/0/com.galaxylivesubtitle.app/files/models",
            isWindows: false,
            directoryExists: p => p == "/data/user/0/com.galaxylivesubtitle.app/files/models");
        Assert.Equal("/data/user/0/com.galaxylivesubtitle.app/files/models", existingTarget);

        // Non-existent leaf walks up to nearest existing parent instead of "/"
        var parentTarget = FileSystemDiskSpaceProbe.ResolveDriveProbeTarget(
            "/data/user/0/com.galaxylivesubtitle.app/files/models",
            isWindows: false,
            directoryExists: p => p == "/data/user/0/com.galaxylivesubtitle.app/files");
        Assert.Equal("/data/user/0/com.galaxylivesubtitle.app/files", parentTarget);
        Assert.NotEqual("/", parentTarget);

        // Windows resolves drive root
        var windowsTarget = FileSystemDiskSpaceProbe.ResolveDriveProbeTarget(
            @"C:\Users\dev\models\vad",
            isWindows: true,
            directoryExists: _ => true);
        Assert.Equal(@"C:\", windowsTarget);
    }

    [Fact]
    public async Task DownloadModelAsync_LargeMultiChunkStream_ThrottlesDownloadingProgressWhilePreservingLifecyclePhases()
    {
        // 4 MB => ~51 chunks of 80 KB; throttled reporting must avoid flooding Android UI thread
        var payload = TestModelFixtures.CreateDeterministicPayload(4 * 1024 * 1024, seed: 77);
        var descriptor = new ModelDescriptor(
            Id: "large-throttle-model",
            DisplayName: "Large Throttle Test",
            Category: ModelCategory.Mt,
            EngineType: ModelEngineType.LlamaCpp,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/large.gguf",
            FileName: "large.gguf",
            FileSizeBytes: payload.Length,
            Sha256: TestModelFixtures.ComputeSha256(payload),
            PromptTemplate: "{source_text}");

        using var httpClient = new HttpClient(StubHttpMessageHandler.FromRoutes(new Dictionary<string, byte[]>
        {
            [descriptor.DownloadUrl] = payload
        }));

        var registry = new InstalledModelRegistry(_modelsRoot);
        var downloader = new ModelDownloadManager(_modelsRoot, httpClient, new TestModelFixtures.StubDiskSpaceProbe(100_000_000), registry);
        var reported = new List<DownloadProgress>();
        var progress = new TestModelFixtures.SyncProgress<DownloadProgress>(reported.Add);

        var record = await downloader.DownloadModelAsync(descriptor, progress);

        Assert.True(File.Exists(record.PrimaryFilePath));
        var downloadingReports = reported.Count(p => p.Phase == DownloadPhase.Downloading);
        Assert.InRange(downloadingReports, 1, 20);
        Assert.Contains(reported, p => p.Phase == DownloadPhase.CheckingStorage);
        Assert.Contains(reported, p => p.Phase == DownloadPhase.VerifyingHash);
        Assert.Contains(reported, p => p.Phase == DownloadPhase.MovingAtomically);
        Assert.Equal(DownloadPhase.Completed, reported[^1].Phase);
        Assert.Equal(100.0, reported[^1].Percentage);
    }

    [Fact]
    public async Task DownloadModelAsync_CreatesMissingModelsRootBeforeProbingDiskSpace()
    {
        var missingRoot = Path.Combine(_modelsRoot, "nested", "models");
        Assert.False(Directory.Exists(missingRoot));

        var payload = TestModelFixtures.CreateDeterministicPayload(4096, seed: 11);
        var descriptor = new ModelDescriptor(
            Id: "auto-dir-model",
            DisplayName: "Auto Dir Model",
            Category: ModelCategory.Vad,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/vad.onnx",
            FileName: "vad.onnx",
            FileSizeBytes: payload.Length,
            Sha256: TestModelFixtures.ComputeSha256(payload));

        var existedAtProbeTime = false;
        var probe = new DelegateDiskSpaceProbe(path =>
        {
            existedAtProbeTime = Directory.Exists(path);
            return 50_000_000;
        });

        using var httpClient = new HttpClient(StubHttpMessageHandler.FromRoutes(new Dictionary<string, byte[]>
        {
            [descriptor.DownloadUrl] = payload
        }));

        var registry = new InstalledModelRegistry(missingRoot);
        var downloader = new ModelDownloadManager(missingRoot, httpClient, probe, registry);

        await downloader.DownloadModelAsync(descriptor);

        Assert.True(existedAtProbeTime);
    }

    private sealed class DelegateDiskSpaceProbe(Func<string, long> onProbe) : IDiskSpaceProbe
    {
        public long GetAvailableFreeSpaceBytes(string directoryPath) => onProbe(directoryPath);
    }
}
