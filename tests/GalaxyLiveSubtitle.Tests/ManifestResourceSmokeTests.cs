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
        Assert.Equal(20, manifest.Models.Count);

        var categories = manifest.Models.Select(static m => m.Category).ToHashSet();
        Assert.Contains(ModelCategory.Vad, categories);
        Assert.Contains(ModelCategory.Stt, categories);
        Assert.Contains(ModelCategory.Mt, categories);

        // Every bundled catalog model must stay within the 2 GB mobile budget
        const long twoGiB = 2L * 1024 * 1024 * 1024;
        foreach (var model in manifest.Models)
        {
            Assert.InRange(model.TotalRequiredBytes, 1, twoGiB);
        }

        var byId = manifest.Models.ToDictionary(static m => m.Id, StringComparer.Ordinal);
        string[] expectedIds =
        [
            "silero-vad-int8",
            "silero-vad-v5",
            "whisper-large-v3-turbo-int8",
            "sense-voice-small-fp32-20240717",
            "whisper-small-int8",
            "sense-voice-small-int8-20240717",
            "haas-ja-v1.0-int8",
            "parakeet-tdt-ctc-0.6b-ja-int8",
            "reazonspeech-k2-v2-ja-en-int8",
            "hy-mt1.5-1.8b-q6_k",
            "hy-mt1.5-1.8b-q8_0",
            "hy-mt1.5-1.8b-q4_k_m",
            "hy-mt3-1.8b-q8_0",
            "hy-mt3-1.8b-q4_k_m",
            "translategemma-4b-q3_k_s",
            "qwen3.5-2b-q6_k",
            "qwen3.5-0.8b-q4_0",
            "exaone-4.0-1.2b-q8_0",
            "kanana-2-o-1.3b-q8_0",
            "kanana-2-o-1.3b-q5_k_m"
        ];
        foreach (var id in expectedIds)
        {
            Assert.True(byId.ContainsKey(id), $"Missing expected catalog model '{id}'.");
        }

        // Whisper Large v3 Turbo has decoder + tokens companion files
        var whisperTurbo = byId["whisper-large-v3-turbo-int8"];
        Assert.Contains(whisperTurbo.CompanionFiles, static f => f.FileName == "turbo-decoder.int8.onnx");
        Assert.Contains(whisperTurbo.CompanionFiles, static f => f.FileName == "turbo-tokens.txt");

        var senseVoice = byId["sense-voice-small-int8-20240717"];
        Assert.Contains(senseVoice.CompanionFiles, static f => f.FileName == "tokens.txt");

        // Japanese-dedicated STT companion topologies
        var haasJa = byId["haas-ja-v1.0-int8"];
        Assert.Contains(haasJa.CompanionFiles, static f => f.FileName == "decoder.int8.onnx");
        Assert.Contains(haasJa.CompanionFiles, static f => f.FileName == "joiner.int8.onnx");
        Assert.Contains(haasJa.CompanionFiles, static f => f.FileName == "tokens.txt");

        var parakeetJa = byId["parakeet-tdt-ctc-0.6b-ja-int8"];
        Assert.Contains(parakeetJa.CompanionFiles, static f => f.FileName == "tokens.txt");

        var reazonJaEn = byId["reazonspeech-k2-v2-ja-en-int8"];
        Assert.Contains(reazonJaEn.CompanionFiles, static f => f.FileName == "decoder-epoch-35-avg-1.int8.onnx");
        Assert.Contains(reazonJaEn.CompanionFiles, static f => f.FileName == "joiner-epoch-35-avg-1.int8.onnx");
        Assert.Contains(reazonJaEn.CompanionFiles, static f => f.FileName == "tokens.txt");

        // Official model-specific prompt templates
        Assert.Contains("<｜hy_User｜>", byId["hy-mt1.5-1.8b-q6_k"].PromptTemplate);
        Assert.Contains("<｜hy_Assistant｜>", byId["hy-mt1.5-1.8b-q6_k"].PromptTemplate);
        Assert.Contains("<｜hy_User｜>", byId["hy-mt3-1.8b-q8_0"].PromptTemplate);
        Assert.Contains("<｜hy_Assistant｜>", byId["hy-mt3-1.8b-q8_0"].PromptTemplate);
        Assert.Contains("<｜hy_User｜>", byId["hy-mt3-1.8b-q4_k_m"].PromptTemplate);
        Assert.Contains("<start_of_turn>user", byId["translategemma-4b-q3_k_s"].PromptTemplate);
        Assert.Contains("<end_of_turn>\n<start_of_turn>model\n", byId["translategemma-4b-q3_k_s"].PromptTemplate);
        Assert.Contains("<think>\n\n</think>", byId["qwen3.5-2b-q6_k"].PromptTemplate);
        Assert.Contains("[|system|]", byId["exaone-4.0-1.2b-q8_0"].PromptTemplate);
        Assert.Contains("[|endofturn|]", byId["exaone-4.0-1.2b-q8_0"].PromptTemplate);
        Assert.Contains("<think>\n\n</think>\n\n", byId["kanana-2-o-1.3b-q8_0"].PromptTemplate);
        Assert.Contains("Kanana", byId["kanana-2-o-1.3b-q8_0"].DisplayName);
        Assert.Contains("<think>\n\n</think>\n\n", byId["kanana-2-o-1.3b-q5_k_m"].PromptTemplate);

        foreach (var model in manifest.Models.Where(static m => m.Category == ModelCategory.Mt))
        {
            Assert.NotNull(model.PromptTemplate);
            Assert.Contains("{source_lang}", model.PromptTemplate);
            Assert.Contains("{context_block}", model.PromptTemplate);
            Assert.Contains("{source_text}", model.PromptTemplate);
            Assert.True(model.RecommendedGpuLayerCount > 0);
        }
    }
}
