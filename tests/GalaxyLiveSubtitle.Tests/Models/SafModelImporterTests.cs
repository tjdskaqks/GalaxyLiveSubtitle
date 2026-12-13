using System.Text;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Models;

public sealed class SafModelImporterTests : IDisposable
{
    private readonly string _modelsRoot = Path.Combine(Path.GetTempPath(), $"gls-saf-test-{Guid.NewGuid():N}");

    public SafModelImporterTests()
    {
        Directory.CreateDirectory(_modelsRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_modelsRoot))
        {
            Directory.Delete(_modelsRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ImportFromSafAsync_ValidPrimaryAndCompanion_RegistersWithImportedViaSafTrue()
    {
        var primaryBytes = ModelDownloadManagerTests.CreateDeterministicPayload(120_000, seed: 99);
        var tokensBytes = Encoding.UTF8.GetBytes("0 <blk>\n1 hello\n");

        var descriptor = new ModelDescriptor(
            Id: "sense-voice-knox",
            DisplayName: "SenseVoice Knox",
            Category: ModelCategory.Stt,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "20240717",
            DownloadUrl: "https://cdn.example.com/model.int8.onnx",
            FileName: "model.int8.onnx",
            FileSizeBytes: primaryBytes.Length,
            Sha256: ModelDownloadManagerTests.ComputeSha256(primaryBytes),
            CompanionFiles:
            [
                new CompanionFileDescriptor(
                    FileName: "tokens.txt",
                    DownloadUrl: "https://cdn.example.com/tokens.txt",
                    FileSizeBytes: tokensBytes.Length,
                    Sha256: ModelDownloadManagerTests.ComputeSha256(tokensBytes))
            ]);

        var safSource = new DictionarySafStreamSource(new Dictionary<string, byte[]>
        {
            ["content://com.android.externalstorage.documents/document/primary%3Amodel.int8.onnx"] = primaryBytes,
            ["content://com.android.externalstorage.documents/document/primary%3Atokens.txt"] = tokensBytes
        });

        var registry = new InstalledModelRegistry(_modelsRoot);
        var importer = new SafModelImporter(_modelsRoot, safSource, new ModelDownloadManagerTests.StubDiskSpaceProbe(10_000_000), registry);

        var phases = new List<DownloadPhase>();
        var progress = new ModelDownloadManagerTests.SyncProgress<DownloadProgress>(p => phases.Add(p.Phase));

        var record = await importer.ImportFromSafAsync(
            descriptor,
            contentUri: "content://com.android.externalstorage.documents/document/primary%3Amodel.int8.onnx",
            companionContentUris: new Dictionary<string, string>
            {
                ["tokens.txt"] = "content://com.android.externalstorage.documents/document/primary%3Atokens.txt"
            },
            progress: progress);

        Assert.True(record.ImportedViaSaf);
        Assert.Equal("sense-voice-knox", record.ModelId);
        Assert.Equal(primaryBytes, await File.ReadAllBytesAsync(record.PrimaryFilePath));
        Assert.Equal(tokensBytes, await File.ReadAllBytesAsync(record.CompanionFilePaths["tokens.txt"]));
        Assert.Contains(DownloadPhase.Completed, phases);
        Assert.Empty(Directory.GetFiles(_modelsRoot, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ImportFromSafAsync_HashMismatch_DeletesTempAndThrowsModelIntegrityException()
    {
        var expectedBytes = ModelDownloadManagerTests.CreateDeterministicPayload(4096, seed: 5);
        var wrongBytes = ModelDownloadManagerTests.CreateDeterministicPayload(4096, seed: 6);

        var descriptor = new ModelDescriptor(
            Id: "mt-knox",
            DisplayName: "MT Knox",
            Category: ModelCategory.Mt,
            EngineType: ModelEngineType.LlamaCpp,
            Version: "1.5.0",
            DownloadUrl: "https://cdn.example.com/mt.gguf",
            FileName: "mt.gguf",
            FileSizeBytes: expectedBytes.Length,
            Sha256: ModelDownloadManagerTests.ComputeSha256(expectedBytes),
            PromptTemplate: "{source_text}");

        var safSource = new DictionarySafStreamSource(new Dictionary<string, byte[]>
        {
            ["content://knox/mt.gguf"] = wrongBytes
        });

        var registry = new InstalledModelRegistry(_modelsRoot);
        var importer = new SafModelImporter(_modelsRoot, safSource, new ModelDownloadManagerTests.StubDiskSpaceProbe(10_000_000), registry);

        await Assert.ThrowsAsync<ModelIntegrityException>(() =>
            importer.ImportFromSafAsync(descriptor, "content://knox/mt.gguf"));

        Assert.Empty(Directory.GetFiles(_modelsRoot, "*.tmp", SearchOption.AllDirectories));
        Assert.Empty(await registry.GetAllAsync());
    }

    [Fact]
    public async Task ImportFromSafAsync_InsufficientStorage_ThrowsBeforeOpeningStream()
    {
        var descriptor = new ModelDescriptor(
            Id: "mt-big",
            DisplayName: "MT Big",
            Category: ModelCategory.Mt,
            EngineType: ModelEngineType.LlamaCpp,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/mt.gguf",
            FileName: "mt.gguf",
            FileSizeBytes: 500_000,
            Sha256: new string('e', 64),
            PromptTemplate: "{source_text}");

        var opened = false;
        var safSource = new DelegateSafStreamSource((_, _) =>
        {
            opened = true;
            return Task.FromResult<Stream>(new MemoryStream());
        });

        var importer = new SafModelImporter(
            _modelsRoot,
            safSource,
            new ModelDownloadManagerTests.StubDiskSpaceProbe(availableBytes: 100_000),
            new InstalledModelRegistry(_modelsRoot));

        await Assert.ThrowsAsync<InsufficientStorageException>(() =>
            importer.ImportFromSafAsync(descriptor, "content://knox/mt.gguf"));

        Assert.False(opened);
    }

    [Fact]
    public async Task ImportFromSafAsync_MissingCompanionUri_ThrowsArgumentException()
    {
        var descriptor = new ModelDescriptor(
            Id: "stt-missing-uri",
            DisplayName: "STT",
            Category: ModelCategory.Stt,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "1.0.0",
            DownloadUrl: "https://cdn.example.com/stt.onnx",
            FileName: "stt.onnx",
            FileSizeBytes: 1024,
            Sha256: new string('a', 64),
            CompanionFiles:
            [
                new CompanionFileDescriptor("tokens.txt", "https://cdn.example.com/tokens.txt", 64, new string('b', 64))
            ]);

        var safSource = new DictionarySafStreamSource(new Dictionary<string, byte[]>
        {
            ["content://knox/stt.onnx"] = new byte[1024]
        });

        var importer = new SafModelImporter(
            _modelsRoot,
            safSource,
            new ModelDownloadManagerTests.StubDiskSpaceProbe(10_000_000),
            new InstalledModelRegistry(_modelsRoot));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            importer.ImportFromSafAsync(descriptor, "content://knox/stt.onnx", companionContentUris: null));
    }

    internal sealed class DictionarySafStreamSource(IReadOnlyDictionary<string, byte[]> files) : ISafStreamSource
    {
        public Task<Stream> OpenReadAsync(string contentUri, CancellationToken ct = default)
        {
            if (!files.TryGetValue(contentUri, out var data))
            {
                throw new FileNotFoundException($"SAF URI not found: {contentUri}");
            }

            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }

    private sealed class DelegateSafStreamSource(Func<string, CancellationToken, Task<Stream>> opener) : ISafStreamSource
    {
        public Task<Stream> OpenReadAsync(string contentUri, CancellationToken ct = default) => opener(contentUri, ct);
    }
}
