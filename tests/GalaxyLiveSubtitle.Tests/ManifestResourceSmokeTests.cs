using GalaxyLiveSubtitle.Core;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using Xunit;

namespace GalaxyLiveSubtitle.Tests;

public sealed class ManifestResourceSmokeTests
{
    [Fact]
    public void EmbeddedDefaultManifest_IsValidJson_AndContainsRequiredCategoriesAndModels()
    {
        var json = DefaultManifestResource.ReadJson();
        Assert.False(string.IsNullOrWhiteSpace(json));

        // Delegates JSON syntax, URL, size, and 64-char SHA-256 hex validation to ModelManifestParser
        var manifest = ModelManifestParser.Parse(json);

        Assert.Equal("1.0", manifest.SchemaVersion);
        Assert.Equal(6, manifest.Models.Count);

        var categories = manifest.Models.Select(static m => m.Category).ToHashSet();
        Assert.Contains(ModelCategory.Vad, categories);
        Assert.Contains(ModelCategory.Stt, categories);
        Assert.Contains(ModelCategory.Mt, categories);

        var byId = manifest.Models.ToDictionary(static m => m.Id, StringComparer.Ordinal);
        Assert.True(byId.ContainsKey("silero-vad-int8"));
        Assert.True(byId.ContainsKey("silero-vad-v5"));
        Assert.True(byId.ContainsKey("sense-voice-small-int8-20240717"));
        Assert.True(byId.ContainsKey("qwen2.5-0.5b-instruct-q4_0"));
        Assert.True(byId.ContainsKey("hy-mt1.5-1.8b-q4_k_m"));
        Assert.True(byId.ContainsKey("qwen2.5-1.5b-instruct-q4_k_m"));

        var senseVoice = byId["sense-voice-small-int8-20240717"];
        Assert.Contains(senseVoice.CompanionFiles, static f => f.FileName == "tokens.txt");

        foreach (var (mtId, expectedLayers) in new[]
        {
            ("qwen2.5-0.5b-instruct-q4_0", 24),
            ("hy-mt1.5-1.8b-q4_k_m", 28),
            ("qwen2.5-1.5b-instruct-q4_k_m", 28)
        })
        {
            var model = byId[mtId];
            Assert.NotNull(model.PromptTemplate);
            Assert.Contains("{source_lang}", model.PromptTemplate);
            Assert.Contains("{context_block}", model.PromptTemplate);
            Assert.Contains("{source_text}", model.PromptTemplate);
            Assert.Equal(expectedLayers, model.RecommendedGpuLayerCount);
        }
    }
}
