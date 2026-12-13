using System.Net;
using System.Text;
using GalaxyLiveSubtitle.Core;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Models;

public sealed class ModelManifestParserTests
{
    private const string ValidShaA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ValidShaB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void Parse_EmbeddedDefaultManifest_SucceedsAndMapsAllModelsAndCompanionFiles()
    {
        var json = DefaultManifestResource.ReadJson();

        var manifest = ModelManifestParser.Parse(json);

        Assert.Equal("1.0", manifest.SchemaVersion);
        Assert.Equal(4, manifest.Models.Count);

        var vad = Assert.Single(manifest.Models, m => m.Id == "silero-vad-v5");
        Assert.Equal(ModelCategory.Vad, vad.Category);
        Assert.Equal(ModelEngineType.SherpaOnnx, vad.EngineType);
        Assert.Equal("Silero VAD v5", vad.DisplayName);
        Assert.Equal(2327524L, vad.FileSizeBytes);

        var stt = Assert.Single(manifest.Models, m => m.Id == "sense-voice-small-int8-20240717");
        Assert.Equal(ModelCategory.Stt, stt.Category);
        var companion = Assert.Single(stt.CompanionFiles);
        Assert.Equal("tokens.txt", companion.FileName);
        Assert.Equal(315214L, companion.FileSizeBytes);

        var mt = Assert.Single(manifest.Models, m => m.Id == "hy-mt1.5-1.8b-q4_k_m");
        Assert.Equal(ModelCategory.Mt, mt.Category);
        Assert.Equal(ModelEngineType.LlamaCpp, mt.EngineType);
        Assert.Equal(28, mt.RecommendedGpuLayerCount);
        Assert.Contains("{source_text}", mt.PromptTemplate);
    }

    [Fact]
    public void Parse_CaseInsensitiveEnumsAndFileSizeBytesAlias_Succeeds()
    {
        var json = $$"""
        {
          "schemaVersion": "1.0",
          "updatedAt": "2026-12-13T00:00:00Z",
          "catalogUrl": "https://cdn.example.com/models_manifest.json",
          "models": [
            {
              "id": "omni-v1",
              "displayName": "Omni Model",
              "category": "OMNI",
              "engineType": "llamacpp",
              "version": "1.0.0",
              "downloadUrl": "https://cdn.example.com/omni.gguf",
              "fileName": "omni.gguf",
              "fileSizeBytes": 4096,
              "sha256": "{{ValidShaA.ToUpperInvariant()}}",
              "recommendedGpuLayerCount": 16,
              "companionFiles": []
            }
          ]
        }
        """;

        var manifest = ModelManifestParser.Parse(json);

        Assert.Equal("https://cdn.example.com/models_manifest.json", manifest.CatalogUrl);
        var model = Assert.Single(manifest.Models);
        Assert.Equal(ModelCategory.Omni, model.Category);
        Assert.Equal(ModelEngineType.LlamaCpp, model.EngineType);
        Assert.Equal("Omni Model", model.DisplayName);
        Assert.Equal(4096L, model.FileSizeBytes);
        Assert.Equal(ValidShaA, model.Sha256);
    }

    [Fact]
    public void Parse_EmptyModelsArray_ThrowsManifestValidationException()
    {
        const string json = """
        {
          "schemaVersion": "1.0",
          "updatedAt": "2026-12-13T00:00:00Z",
          "models": []
        }
        """;

        Assert.Throws<ManifestValidationException>(() => ModelManifestParser.Parse(json));
    }

    [Fact]
    public void Parse_DuplicateModelIds_ThrowsManifestValidationException()
    {
        var json = $$"""
        {
          "schemaVersion": "1.0",
          "updatedAt": "2026-12-13T00:00:00Z",
          "models": [
            {
              "id": "dup-model",
              "displayName": "One",
              "category": "vad",
              "engineType": "SherpaOnnx",
              "version": "1.0.0",
              "downloadUrl": "https://example.com/a.onnx",
              "fileName": "a.onnx",
              "fileSizeBytes": 100,
              "sha256": "{{ValidShaA}}"
            },
            {
              "id": "DUP-MODEL",
              "displayName": "Two",
              "category": "vad",
              "engineType": "SherpaOnnx",
              "version": "1.0.1",
              "downloadUrl": "https://example.com/b.onnx",
              "fileName": "b.onnx",
              "fileSizeBytes": 200,
              "sha256": "{{ValidShaB}}"
            }
          ]
        }
        """;

        Assert.Throws<ManifestValidationException>(() => ModelManifestParser.Parse(json));
    }

    [Theory]
    [InlineData("http://insecure.example.com/model.onnx", 1024, ValidShaA, "vad", "SherpaOnnx", null)]
    [InlineData("not-a-uri", 1024, ValidShaA, "vad", "SherpaOnnx", null)]
    [InlineData("https://example.com/model.onnx", 0, ValidShaA, "vad", "SherpaOnnx", null)]
    [InlineData("https://example.com/model.onnx", -10, ValidShaA, "vad", "SherpaOnnx", null)]
    [InlineData("https://example.com/model.onnx", 1024, "short-hash", "vad", "SherpaOnnx", null)]
    [InlineData("https://example.com/model.onnx", 1024, "zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz", "vad", "SherpaOnnx", null)]
    [InlineData("https://example.com/model.gguf", 1024, ValidShaA, "mt", "LlamaCpp", null)]
    [InlineData("https://example.com/model.gguf", 1024, ValidShaA, "mt", "LlamaCpp", "Translate without placeholder")]
    public void Parse_InvalidModelField_ThrowsManifestValidationException(
        string downloadUrl,
        long sizeBytes,
        string sha256,
        string category,
        string engineType,
        string? promptTemplate)
    {
        var promptJson = promptTemplate is null ? "null" : $"\"{promptTemplate}\"";
        var json = $$"""
        {
          "schemaVersion": "1.0",
          "updatedAt": "2026-12-13T00:00:00Z",
          "models": [
            {
              "id": "bad-model",
              "displayName": "Bad",
              "category": "{{category}}",
              "engineType": "{{engineType}}",
              "version": "1.0.0",
              "downloadUrl": "{{downloadUrl}}",
              "fileName": "model.bin",
              "fileSizeBytes": {{sizeBytes}},
              "sha256": "{{sha256}}",
              "promptTemplate": {{promptJson}}
            }
          ]
        }
        """;

        Assert.Throws<ManifestValidationException>(() => ModelManifestParser.Parse(json));
    }

    [Fact]
    public void Parse_InvalidCompanionFileSha256_ThrowsManifestValidationException()
    {
        var json = $$"""
        {
          "schemaVersion": "1.0",
          "updatedAt": "2026-12-13T00:00:00Z",
          "models": [
            {
              "id": "stt-bad-companion",
              "displayName": "STT",
              "category": "stt",
              "engineType": "SherpaOnnx",
              "version": "1.0.0",
              "downloadUrl": "https://example.com/model.onnx",
              "fileName": "model.onnx",
              "fileSizeBytes": 1024,
              "sha256": "{{ValidShaA}}",
              "companionFiles": [
                {
                  "fileName": "tokens.txt",
                  "downloadUrl": "https://example.com/tokens.txt",
                  "fileSizeBytes": 64,
                  "sha256": "invalid-sha"
                }
              ]
            }
          ]
        }
        """;

        Assert.Throws<ManifestValidationException>(() => ModelManifestParser.Parse(json));
    }
}

public sealed class ModelCatalogServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"gls-catalog-test-{Guid.NewGuid():N}");

    public ModelCatalogServiceTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task LoadCatalogAsync_NoLocalCache_FallsBackToEmbeddedManifest()
    {
        using var httpClient = new HttpClient(new StubHttpHandler(_ => throw new InvalidOperationException("No network expected")));
        var service = new ModelCatalogService(_tempDir, httpClient);

        var manifest = await service.LoadCatalogAsync();

        Assert.Equal(4, manifest.Models.Count);
        Assert.Contains(manifest.Models, m => m.Id == "silero-vad-v5");
    }

    [Fact]
    public async Task LoadCatalogAsync_CorruptedLocalCache_FallsBackToEmbeddedManifest()
    {
        var cachePath = Path.Combine(_tempDir, ModelCatalogService.CachedManifestFileName);
        await File.WriteAllTextAsync(cachePath, "{ broken json !!!");

        using var httpClient = new HttpClient(new StubHttpHandler(_ => throw new InvalidOperationException("No network expected")));
        var service = new ModelCatalogService(_tempDir, httpClient);

        var manifest = await service.LoadCatalogAsync();

        Assert.Equal(4, manifest.Models.Count);
        Assert.Contains(manifest.Models, m => m.Id == "hy-mt1.5-1.8b-q4_k_m");
    }

    [Fact]
    public async Task RefreshFromRemoteAsync_ValidPayload_AtomicallyUpdatesCacheAndLoadsOnNextCall()
    {
        const string remoteJson = """
        {
          "schemaVersion": "1.0",
          "updatedAt": "2026-12-14T00:00:00Z",
          "catalogUrl": "https://cdn.example.com/models_manifest.json",
          "models": [
            {
              "id": "remote-vad-v6",
              "displayName": "Remote VAD v6",
              "category": "vad",
              "engineType": "SherpaOnnx",
              "version": "6.0.0",
              "downloadUrl": "https://cdn.example.com/vad_v6.onnx",
              "fileName": "vad_v6.onnx",
              "fileSizeBytes": 2048,
              "sha256": "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc"
            }
          ]
        }
        """;

        using var httpClient = new HttpClient(new StubHttpHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(remoteJson, Encoding.UTF8, "application/json")
            }));

        var service = new ModelCatalogService(_tempDir, httpClient);
        var refreshed = await service.RefreshFromRemoteAsync(new Uri("https://cdn.example.com/models_manifest.json"));

        Assert.Single(refreshed.Models);
        Assert.Equal("remote-vad-v6", refreshed.Models[0].Id);

        var loaded = await service.LoadCatalogAsync();
        Assert.Single(loaded.Models);
        Assert.Equal("remote-vad-v6", loaded.Models[0].Id);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
    }

    [Fact]
    public async Task RefreshFromRemoteAsync_InvalidRemoteManifest_PreservesExistingCache()
    {
        const string initialCache = """
        {
          "schemaVersion": "1.0",
          "updatedAt": "2026-12-13T00:00:00Z",
          "models": [
            {
              "id": "cached-vad",
              "displayName": "Cached VAD",
              "category": "vad",
              "engineType": "SherpaOnnx",
              "version": "1.0.0",
              "downloadUrl": "https://cdn.example.com/cached.onnx",
              "fileName": "cached.onnx",
              "fileSizeBytes": 512,
              "sha256": "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd"
            }
          ]
        }
        """;
        var cachePath = Path.Combine(_tempDir, ModelCatalogService.CachedManifestFileName);
        await File.WriteAllTextAsync(cachePath, initialCache);

        using var httpClient = new HttpClient(new StubHttpHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"schemaVersion":"1.0","models":[]}""", Encoding.UTF8, "application/json")
            }));

        var service = new ModelCatalogService(_tempDir, httpClient);

        await Assert.ThrowsAsync<ManifestValidationException>(() =>
            service.RefreshFromRemoteAsync(new Uri("https://cdn.example.com/broken.json")));

        var stillLoaded = await service.LoadCatalogAsync();
        Assert.Single(stillLoaded.Models);
        Assert.Equal("cached-vad", stillLoaded.Models[0].Id);
    }

    [Fact]
    public async Task RefreshFromRemoteAsync_HttpFailure_PreservesExistingCacheAndThrows()
    {
        const string initialCache = """
        {
          "schemaVersion": "1.0",
          "updatedAt": "2026-12-13T00:00:00Z",
          "models": [
            {
              "id": "cached-stt",
              "displayName": "Cached STT",
              "category": "stt",
              "engineType": "SherpaOnnx",
              "version": "1.0.0",
              "downloadUrl": "https://cdn.example.com/stt.onnx",
              "fileName": "stt.onnx",
              "fileSizeBytes": 512,
              "sha256": "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee"
            }
          ]
        }
        """;
        await File.WriteAllTextAsync(Path.Combine(_tempDir, ModelCatalogService.CachedManifestFileName), initialCache);

        using var httpClient = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var service = new ModelCatalogService(_tempDir, httpClient);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.RefreshFromRemoteAsync(new Uri("https://cdn.example.com/manifest.json")));

        var loaded = await service.LoadCatalogAsync();
        Assert.Equal("cached-stt", Assert.Single(loaded.Models).Id);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
