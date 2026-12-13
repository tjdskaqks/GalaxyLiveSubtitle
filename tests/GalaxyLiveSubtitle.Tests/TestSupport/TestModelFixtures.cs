using System.Security.Cryptography;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Tests.TestSupport;

internal static class TestModelFixtures
{
    public static (InstalledModelRecord Record, ModelDescriptor Descriptor) CreateModelFixture(
        string id,
        ModelCategory category,
        ModelEngineType engineType,
        string? promptTemplate = null)
    {
        var effectivePrompt = promptTemplate ?? (category == ModelCategory.Mt ? "Translate {source_lang}:\n{context_block}{source_text}" : null);
        var desc = new ModelDescriptor(
            Id: id,
            DisplayName: id,
            Category: category,
            EngineType: engineType,
            Version: "1.0.0",
            DownloadUrl: $"https://cdn.example.com/{id}.bin",
            FileName: $"{id}.bin",
            FileSizeBytes: 1024,
            Sha256: new string('a', 64),
            PromptTemplate: effectivePrompt);

        var rec = new InstalledModelRecord(
            ModelId: id,
            Category: category,
            EngineType: engineType,
            Version: "1.0.0",
            PrimaryFilePath: $"/tmp/{id}.bin",
            CompanionFilePaths: new Dictionary<string, string>(),
            InstalledAtUtc: DateTimeOffset.UtcNow,
            TotalSizeBytes: 1024,
            ImportedViaSaf: false);

        return (rec, desc);
    }

    public static byte[] CreateDeterministicPayload(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    public static string ComputeSha256(byte[] data)
        => Convert.ToHexStringLower(SHA256.HashData(data));

    public sealed class StubDiskSpaceProbe(long availableBytes) : IDiskSpaceProbe
    {
        public long GetAvailableFreeSpaceBytes(string directoryPath) => availableBytes;
    }

    public sealed class SyncProgress<T>(Action<T> callback) : IProgress<T>
    {
        public void Report(T value) => callback(value);
    }

    public sealed class DictionarySafStreamSource(IReadOnlyDictionary<string, byte[]> files) : ISafStreamSource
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
}
