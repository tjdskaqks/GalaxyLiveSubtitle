using System.Text.Json;
using System.Text.RegularExpressions;
using GalaxyLiveSubtitle.Core;
using Xunit;

namespace GalaxyLiveSubtitle.Tests;

public sealed partial class ManifestResourceSmokeTests
{
    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256HexRegex();

    [Fact]
    public void EmbeddedDefaultManifest_IsValidJson_AndContainsRequiredCategoriesAndModels()
    {
        var json = DefaultManifestResource.ReadJson();
        Assert.False(string.IsNullOrWhiteSpace(json));

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal("1.0", root.GetProperty("schemaVersion").GetString());

        var models = root.GetProperty("models").EnumerateArray().ToList();
        Assert.True(models.Count >= 4);

        var categories = models
            .Select(m => m.GetProperty("category").GetString())
            .Where(c => c is not null)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("vad", categories);
        Assert.Contains("stt", categories);
        Assert.Contains("mt", categories);

        var byId = models.ToDictionary(m => m.GetProperty("id").GetString()!, StringComparer.Ordinal);

        Assert.True(byId.ContainsKey("silero-vad-v5"));
        Assert.True(byId.ContainsKey("sense-voice-small-int8-20240717"));
        Assert.True(byId.ContainsKey("hy-mt1.5-1.8b-q4_k_m"));
        Assert.True(byId.ContainsKey("qwen2.5-1.5b-instruct-q4_k_m"));

        foreach (var model in models)
        {
            var sha256 = model.GetProperty("sha256").GetString();
            Assert.NotNull(sha256);
            Assert.Matches(Sha256HexRegex(), sha256);
        }

        // Verify STT companion file (tokens.txt)
        var senseVoice = byId["sense-voice-small-int8-20240717"];
        var companionFiles = senseVoice.GetProperty("companionFiles").EnumerateArray().ToList();
        Assert.Contains(companionFiles, f => f.GetProperty("fileName").GetString() == "tokens.txt");
        foreach (var companion in companionFiles)
        {
            var companionSha = companion.GetProperty("sha256").GetString();
            Assert.NotNull(companionSha);
            Assert.Matches(Sha256HexRegex(), companionSha);
        }

        // Verify MT models carry Korean subtitle promptTemplate placeholders
        foreach (var mtId in new[] { "hy-mt1.5-1.8b-q4_k_m", "qwen2.5-1.5b-instruct-q4_k_m" })
        {
            var template = byId[mtId].GetProperty("promptTemplate").GetString();
            Assert.NotNull(template);
            Assert.Contains("{source_lang}", template);
            Assert.Contains("{context_block}", template);
            Assert.Contains("{source_text}", template);
            Assert.Equal(28, byId[mtId].GetProperty("recommendedGpuLayerCount").GetInt32());
        }
    }
}
