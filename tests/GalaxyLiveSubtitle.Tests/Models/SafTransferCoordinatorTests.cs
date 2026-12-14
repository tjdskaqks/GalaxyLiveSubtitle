using GalaxyLiveSubtitle.Core;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Models;

public sealed class SafTransferCoordinatorTests
{
    [Fact]
    public void MatchImportableModels_MatchesCompleteBundlesCaseInsensitively_AndReportsIncompleteCompanions()
    {
        var manifest = ModelManifestParser.Parse(DefaultManifestResource.ReadJson());

        var folderFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Complete VAD (uppercase filename to verify case-insensitive match)
            ["SILERO_VAD.INT8.ONNX"] = "content://tree/doc/vad",
            // Complete Whisper Turbo (primary + 2 companions)
            ["turbo-encoder.int8.onnx"] = "content://tree/doc/enc",
            ["turbo-decoder.int8.onnx"] = "content://tree/doc/dec",
            ["turbo-tokens.txt"] = "content://tree/doc/tok",
            // Complete HY-MT Q6_K
            ["HY-MT1.5-1.8B-Q6_K.gguf"] = "content://tree/doc/mt",
            // Incomplete Whisper Small (missing small-decoder.int8.onnx and small-tokens.txt)
            ["small-encoder.int8.onnx"] = "content://tree/doc/small-enc"
        };

        var result = SafTransferCoordinator.MatchImportableModels(manifest.Models, folderFiles);

        Assert.Equal(3, result.MatchedModels.Count);
        var vad = Assert.Single(result.MatchedModels, m => m.Descriptor.Id == "silero-vad-int8");
        Assert.Equal("content://tree/doc/vad", vad.PrimaryUri);
        Assert.Empty(vad.CompanionUris);

        var whisper = Assert.Single(result.MatchedModels, m => m.Descriptor.Id == "whisper-large-v3-turbo-int8");
        Assert.Equal("content://tree/doc/enc", whisper.PrimaryUri);
        Assert.Equal("content://tree/doc/dec", whisper.CompanionUris["turbo-decoder.int8.onnx"]);
        Assert.Equal("content://tree/doc/tok", whisper.CompanionUris["turbo-tokens.txt"]);

        var mt = Assert.Single(result.MatchedModels, m => m.Descriptor.Id == "hy-mt1.5-1.8b-q6_k");
        Assert.Equal("content://tree/doc/mt", mt.PrimaryUri);

        // Incomplete Whisper Small reported with exact missing companion names
        var incomplete = Assert.Single(result.IncompleteModels, i => i.Descriptor.Id == "whisper-small-int8");
        Assert.Contains("small-decoder.int8.onnx", incomplete.MissingFileNames);
        Assert.Contains("small-tokens.txt", incomplete.MissingFileNames);
    }

    [Fact]
    public void BuildExportPlan_DeduplicatesSharedCompanionFileNames_AndTracksMissingFilesSafely()
    {
        var installed = new List<InstalledModelRecord>
        {
            new(
                ModelId: "sense-voice-small-int8-20240717",
                Category: ModelCategory.Stt,
                EngineType: ModelEngineType.SherpaOnnx,
                Version: "20240717",
                PrimaryFilePath: "/models/sv-int8/model.int8.onnx",
                CompanionFilePaths: new Dictionary<string, string> { ["tokens.txt"] = "/models/sv-int8/tokens.txt" },
                InstalledAtUtc: DateTimeOffset.UtcNow,
                TotalSizeBytes: 240_000_000,
                ImportedViaSaf: false),
            new(
                ModelId: "sense-voice-small-fp32-20240717",
                Category: ModelCategory.Stt,
                EngineType: ModelEngineType.SherpaOnnx,
                Version: "20240717-fp32",
                PrimaryFilePath: "/models/sv-fp32/model.onnx",
                CompanionFilePaths: new Dictionary<string, string> { ["tokens.txt"] = "/models/sv-fp32/tokens.txt" },
                InstalledAtUtc: DateTimeOffset.UtcNow,
                TotalSizeBytes: 938_000_000,
                ImportedViaSaf: false),
            new(
                ModelId: "broken-model",
                Category: ModelCategory.Vad,
                EngineType: ModelEngineType.SherpaOnnx,
                Version: "1.0",
                PrimaryFilePath: "/models/missing/gone.onnx",
                CompanionFilePaths: new Dictionary<string, string>(),
                InstalledAtUtc: DateTimeOffset.UtcNow,
                TotalSizeBytes: 1000,
                ImportedViaSaf: false)
        };

        var fakeSizes = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["/models/sv-int8/model.int8.onnx"] = 239_000_000,
            ["/models/sv-int8/tokens.txt"] = 315_894,
            ["/models/sv-fp32/model.onnx"] = 937_000_000,
            ["/models/sv-fp32/tokens.txt"] = 315_894
        };

        var plan = SafTransferCoordinator.BuildExportPlan(
            installed,
            fileExists: path => fakeSizes.ContainsKey(path),
            getFileSize: path => fakeSizes[path]);

        // tokens.txt is shared by both SenseVoice models and must be exported only once
        Assert.Equal(3, plan.Files.Count);
        Assert.Equal(2, plan.ModelCount);
        Assert.Single(plan.Files, f => f.FileName == "tokens.txt");
        Assert.Equal(239_000_000L + 315_894L + 937_000_000L, plan.TotalBytes);
        Assert.Single(plan.MissingSourceFiles, p => p == "/models/missing/gone.onnx");
    }
}
