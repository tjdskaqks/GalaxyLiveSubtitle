using GalaxyLiveSubtitle.Core.Engines;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Models;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class NativeEngineAdaptersTests
{
    [Fact]
    public void SherpaOnnxVadEngine_BuildConfig_SetsRequiredSileroVadV5Defaults()
    {
        var config = SherpaOnnxVadEngine.BuildConfig("/models/silero_vad.onnx");

        Assert.Equal("/models/silero_vad.onnx", config.SileroVad.Model);
        Assert.Equal(0.45f, config.SileroVad.Threshold, precision: 3);
        Assert.Equal(0.35f, config.SileroVad.MinSilenceDuration, precision: 3);
        Assert.Equal(0.18f, config.SileroVad.MinSpeechDuration, precision: 3);
        Assert.Equal(4.5f, config.SileroVad.MaxSpeechDuration, precision: 3);
        Assert.Equal(512, config.SileroVad.WindowSize);
        Assert.Equal(16_000, config.SampleRate);
        Assert.Equal(2, config.NumThreads);
        Assert.Equal("cpu", config.Provider);
    }

    [Fact]
    public void SherpaOnnxSenseVoiceSttEngine_BuildConfig_SetsRequiredSenseVoiceDefaults()
    {
        var config = SherpaOnnxSenseVoiceSttEngine.BuildConfig(
            modelPath: "/models/model.int8.onnx",
            tokensPath: "/models/tokens.txt");

        Assert.Equal(16_000, config.FeatConfig.SampleRate);
        Assert.Equal(80, config.FeatConfig.FeatureDim);
        Assert.Equal("/models/tokens.txt", config.ModelConfig.Tokens);
        Assert.Equal("/models/model.int8.onnx", config.ModelConfig.SenseVoice.Model);
        Assert.Equal("auto", config.ModelConfig.SenseVoice.Language);
        Assert.Equal(1, config.ModelConfig.SenseVoice.UseInverseTextNormalization);
        Assert.Equal(4, config.ModelConfig.NumThreads);
        Assert.Equal("cpu", config.ModelConfig.Provider);
    }

    [Fact]
    public void LlamaSharpTranslationEngine_BuildModelLoadSpecAndInferenceParams_ConfiguresStatelessLowMemoryDefaults()
    {
        var loadSpec = LlamaSharpTranslationEngine.BuildModelLoadSpec(
            modelPath: "/models/hy-mt1.5-1.8b-q4_k_m.gguf",
            effectiveGpuLayerCount: 28);

        Assert.Equal("/models/hy-mt1.5-1.8b-q4_k_m.gguf", loadSpec.ModelPath);
        Assert.Equal(1024u, loadSpec.ContextSize);
        Assert.Equal(28, loadSpec.GpuLayerCount);
        Assert.Equal(4, loadSpec.Threads);

        // Negative GPU layer requests are clamped to 0 (CPU ARM64 NEON)
        var clampedSpec = LlamaSharpTranslationEngine.BuildModelLoadSpec(
            modelPath: "/models/hy-mt1.5-1.8b-q4_k_m.gguf",
            effectiveGpuLayerCount: -5);
        Assert.Equal(0, clampedSpec.GpuLayerCount);

        var inferenceParams = LlamaSharpTranslationEngine.BuildInferenceParams();
        Assert.Equal(160, inferenceParams.MaxTokens);
        Assert.Contains("<|im_end|>", inferenceParams.AntiPrompts);
        Assert.Contains("\n\n", inferenceParams.AntiPrompts);
        Assert.Contains("<|endoftext|>", inferenceParams.AntiPrompts);

        var sampling = Assert.IsType<LLama.Sampling.DefaultSamplingPipeline>(inferenceParams.SamplingPipeline);
        Assert.Equal(0.15f, sampling.Temperature, precision: 3);
        Assert.Equal(0.9f, sampling.TopP, precision: 3);

        var cleaned = LlamaSharpTranslationEngine.SanitizeTranslationOutput(
            "  안녕하세요, 여러분!<|im_end|>  ",
            inferenceParams.AntiPrompts);
        Assert.Equal("안녕하세요, 여러분!", cleaned);
    }

    [Fact]
    public void LlamaVulkanBackendConfigurator_HandlesCustomVulkanPath_CpuFallback_AndAlreadyLoadedSafely()
    {
        // Case 1: Custom libllama_vulkan.so exists -> Vulkan configured with requested layers
        string? configuredLib = null;
        bool? configuredVulkan = null;
        var customResult = LlamaVulkanBackendConfigurator.Configure(
            requestedGpuLayers: 28,
            customVulkanLibraryPath: "/app/lib/arm64/libllama_vulkan.so",
            fileExists: p => p == "/app/lib/arm64/libllama_vulkan.so",
            isLibraryAlreadyLoaded: () => false,
            applyNativeConfig: (useVulkan, libPath) =>
            {
                configuredVulkan = useVulkan;
                configuredLib = libPath;
                return true;
            });

        Assert.True(customResult.VulkanConfigured);
        Assert.Equal(28, customResult.EffectiveGpuLayerCount);
        Assert.Equal("/app/lib/arm64/libllama_vulkan.so", configuredLib);
        Assert.True(configuredVulkan);

        // Case 2: Vulkan unavailable -> automatic CPU ARM64 NEON fallback (GpuLayerCount = 0)
        var fallbackResult = LlamaVulkanBackendConfigurator.Configure(
            requestedGpuLayers: 28,
            customVulkanLibraryPath: null,
            fileExists: _ => false,
            isLibraryAlreadyLoaded: () => false,
            applyNativeConfig: (_, _) => false);

        Assert.False(fallbackResult.VulkanConfigured);
        Assert.Equal(0, fallbackResult.EffectiveGpuLayerCount);

        // Case 3: Native library already loaded -> safely ignores reconfiguration without throwing
        var applyCalled = false;
        var alreadyLoadedResult = LlamaVulkanBackendConfigurator.Configure(
            requestedGpuLayers: 28,
            customVulkanLibraryPath: null,
            fileExists: _ => false,
            isLibraryAlreadyLoaded: () => true,
            applyNativeConfig: (_, _) =>
            {
                applyCalled = true;
                return true;
            });

        Assert.False(applyCalled);
        Assert.True(alreadyLoadedResult.EffectiveGpuLayerCount >= 0);
    }

    [Fact]
    public async Task DefaultEngineFactory_ResolvesTokensPathAndValidatesEngineTypes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"gls-s4-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var modelFile = Path.Combine(tempDir, "model.int8.onnx");
            var tokensFile = Path.Combine(tempDir, "tokens.txt");
            await File.WriteAllTextAsync(modelFile, "stub");
            await File.WriteAllTextAsync(tokensFile, "a 0\n");

            var descriptor = new ModelDescriptor(
                Id: "sense-voice",
                DisplayName: "SenseVoice",
                Category: ModelCategory.Stt,
                EngineType: ModelEngineType.SherpaOnnx,
                Version: "1.0",
                DownloadUrl: "https://example.com/model.int8.onnx",
                FileName: "model.int8.onnx",
                FileSizeBytes: 4,
                Sha256: new string('a', 64));

            var recordWithCompanion = new InstalledModelRecord(
                ModelId: "sense-voice",
                Category: ModelCategory.Stt,
                EngineType: ModelEngineType.SherpaOnnx,
                Version: "1.0",
                PrimaryFilePath: modelFile,
                CompanionFilePaths: new Dictionary<string, string> { ["tokens.txt"] = tokensFile },
                InstalledAtUtc: DateTimeOffset.UtcNow,
                TotalSizeBytes: 8,
                ImportedViaSaf: false);

            Assert.Equal(tokensFile, DefaultEngineFactory.ResolveTokensPath(recordWithCompanion, descriptor));

            // Sibling directory fallback when CompanionFilePaths is empty
            var recordWithSiblingFallback = recordWithCompanion with
            {
                CompanionFilePaths = new Dictionary<string, string>()
            };
            Assert.Equal(tokensFile, DefaultEngineFactory.ResolveTokensPath(recordWithSiblingFallback, descriptor));

            // Missing tokens.txt throws FileNotFoundException
            File.Delete(tokensFile);
            Assert.Throws<FileNotFoundException>(() =>
                DefaultEngineFactory.ResolveTokensPath(recordWithSiblingFallback, descriptor));

            // Wrong engine type for MT throws NotSupportedException
            var factory = new DefaultEngineFactory();
            var wrongMtRecord = recordWithCompanion with
            {
                Category = ModelCategory.Mt,
                EngineType = ModelEngineType.SherpaOnnx
            };
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                factory.CreateTranslationEngineAsync(wrongMtRecord, descriptor with { Category = ModelCategory.Mt, EngineType = ModelEngineType.SherpaOnnx }));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void InferenceAndEngineTypes_HaveZeroHttpClientDependencies()
    {
        var assembly = typeof(SubtitleOrchestrator).Assembly;
        var targetTypes = assembly.GetTypes()
            .Where(t => t.Namespace is "GalaxyLiveSubtitle.Core.Inference" or "GalaxyLiveSubtitle.Core.Engines")
            .ToArray();

        Assert.NotEmpty(targetTypes);

        foreach (var type in targetTypes)
        {
            var ctorParams = type.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType);
            var fieldTypes = type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Select(f => f.FieldType);

            Assert.DoesNotContain(typeof(HttpClient), ctorParams);
            Assert.DoesNotContain(typeof(HttpClient), fieldTypes);
        }
    }
}
