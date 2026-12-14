using GalaxyLiveSubtitle.Core.Engines;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Tests.TestSupport;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class NativeEngineAdaptersTests
{
    [Fact]
    public void SherpaOnnxVadEngine_BuildConfig_SetsRequiredSileroVadV5Defaults()
    {
        var config = SherpaOnnxVadEngine.BuildConfig("/models/silero_vad.onnx");

        Assert.Equal("/models/silero_vad.onnx", config.SileroVad.Model);
        Assert.Equal(0.50f, config.SileroVad.Threshold, precision: 3);
        Assert.Equal(0.10f, config.SileroVad.MinSilenceDuration, precision: 3);
        Assert.Equal(0.10f, config.SileroVad.MinSpeechDuration, precision: 3);
        Assert.Equal(4.5f, config.SileroVad.MaxSpeechDuration, precision: 3);
        Assert.Equal(512, config.SileroVad.WindowSize);
        Assert.Equal(16_000, config.SampleRate);
        Assert.Equal(1, config.NumThreads);
        Assert.Equal("cpu", config.Provider);
    }

    [Fact]
    public void SherpaOnnxWhisperSttEngine_BuildConfig_SetsWhisperTurboMultilingualDefaults()
    {
        var config = SherpaOnnxWhisperSttEngine.BuildConfig(
            encoderPath: "/models/turbo-encoder.int8.onnx",
            decoderPath: "/models/turbo-decoder.int8.onnx",
            tokensPath: "/models/turbo-tokens.txt");

        Assert.Equal(16_000, config.FeatConfig.SampleRate);
        Assert.Equal(80, config.FeatConfig.FeatureDim);
        Assert.Equal("/models/turbo-encoder.int8.onnx", config.ModelConfig.Whisper.Encoder);
        Assert.Equal("/models/turbo-decoder.int8.onnx", config.ModelConfig.Whisper.Decoder);
        Assert.Equal("/models/turbo-tokens.txt", config.ModelConfig.Tokens);
        Assert.Equal("transcribe", config.ModelConfig.Whisper.Task);
        Assert.Equal(string.Empty, config.ModelConfig.Whisper.Language);
        Assert.Equal(120, config.ModelConfig.Whisper.TailPaddings);
        Assert.Equal(4, config.ModelConfig.NumThreads);
        Assert.Equal("cpu", config.ModelConfig.Provider);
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
    public void SherpaOnnxTransducerSttEngine_BuildConfig_ConfiguresHaasNemoTransducerAndReazonZipformer()
    {
        var haasConfig = SherpaOnnxTransducerSttEngine.BuildConfig(
            encoderPath: "/models/haas/encoder.int8.onnx",
            decoderPath: "/models/haas/decoder.int8.onnx",
            joinerPath: "/models/haas/joiner.int8.onnx",
            tokensPath: "/models/haas/tokens.txt",
            options: new SherpaOnnxTransducerOptions(
                FeatureDim: 128,
                ModelType: "nemo_transducer",
                DefaultLanguageTag: "ja"));

        Assert.Equal(16_000, haasConfig.FeatConfig.SampleRate);
        Assert.Equal(128, haasConfig.FeatConfig.FeatureDim);
        Assert.Equal("/models/haas/encoder.int8.onnx", haasConfig.ModelConfig.Transducer.Encoder);
        Assert.Equal("/models/haas/decoder.int8.onnx", haasConfig.ModelConfig.Transducer.Decoder);
        Assert.Equal("/models/haas/joiner.int8.onnx", haasConfig.ModelConfig.Transducer.Joiner);
        Assert.Equal("/models/haas/tokens.txt", haasConfig.ModelConfig.Tokens);
        Assert.Equal("nemo_transducer", haasConfig.ModelConfig.ModelType);
        Assert.Equal("greedy_search", haasConfig.DecodingMethod);

        var reazonConfig = SherpaOnnxTransducerSttEngine.BuildConfig(
            encoderPath: "/models/reazon/encoder-epoch-35-avg-1.int8.onnx",
            decoderPath: "/models/reazon/decoder-epoch-35-avg-1.int8.onnx",
            joinerPath: "/models/reazon/joiner-epoch-35-avg-1.int8.onnx",
            tokensPath: "/models/reazon/tokens.txt");

        Assert.Equal(80, reazonConfig.FeatConfig.FeatureDim);
        Assert.Equal(string.Empty, reazonConfig.ModelConfig.ModelType);
        Assert.Equal("/models/reazon/joiner-epoch-35-avg-1.int8.onnx", reazonConfig.ModelConfig.Transducer.Joiner);
    }

    [Fact]
    public void SherpaOnnxNeMoCtcSttEngine_BuildConfig_ConfiguresParakeetJapaneseCtcDefaults()
    {
        var config = SherpaOnnxNeMoCtcSttEngine.BuildConfig(
            modelPath: "/models/parakeet-ja/model.int8.onnx",
            tokensPath: "/models/parakeet-ja/tokens.txt",
            options: new SherpaOnnxNeMoCtcOptions(DefaultLanguageTag: "ja"));

        Assert.Equal(16_000, config.FeatConfig.SampleRate);
        Assert.Equal(80, config.FeatConfig.FeatureDim);
        Assert.Equal("/models/parakeet-ja/model.int8.onnx", config.ModelConfig.NeMoCtc.Model);
        Assert.Equal("/models/parakeet-ja/tokens.txt", config.ModelConfig.Tokens);
        Assert.Equal(4, config.ModelConfig.NumThreads);
        Assert.Equal("cpu", config.ModelConfig.Provider);
    }

    [Fact]
    public void LlamaSharpTranslationEngine_BuildModelLoadSpecAndInferenceParams_ConfiguresLowLatencyKvPrefixDefaults()
    {
        var loadSpec = LlamaSharpTranslationEngine.BuildModelLoadSpec(
            modelPath: "/models/hy-mt1.5-1.8b-q4_k_m.gguf",
            effectiveGpuLayerCount: 28);

        Assert.Equal("/models/hy-mt1.5-1.8b-q4_k_m.gguf", loadSpec.ModelPath);
        Assert.Equal(512u, loadSpec.ContextSize);
        Assert.Equal(28, loadSpec.GpuLayerCount);
        Assert.Equal(4, loadSpec.Threads);
        Assert.Equal(128u, loadSpec.BatchSize);
        Assert.Equal(128u, loadSpec.UBatchSize);
        Assert.InRange(loadSpec.BatchThreads, 4, 6);
        Assert.Equal(2u, loadSpec.SeqMax);
        Assert.True(loadSpec.FlashAttention);
        Assert.True(loadSpec.KvUnified);

        // Adaptive dynamic token budget scales cleanly with utterance length
        var shortBudget = LlamaSharpTranslationEngine.ComputeDynamicMaxTokens("<|im_start|>user\nすごい<|im_end|>\n<|im_start|>assistant\n", 96);
        var longBudget = LlamaSharpTranslationEngine.ComputeDynamicMaxTokens(
            "<|im_start|>user\nThis is a much longer spoken dialogue line with multiple clauses to translate naturally.<|im_end|>\n<|im_start|>assistant\n",
            96);
        Assert.InRange(shortBudget, 28, 40);
        Assert.Equal(96, longBudget);

        // Negative GPU layer requests are clamped to 0 (CPU ARM64 NEON)
        var clampedSpec = LlamaSharpTranslationEngine.BuildModelLoadSpec(
            modelPath: "/models/hy-mt1.5-1.8b-q4_k_m.gguf",
            effectiveGpuLayerCount: -5);
        Assert.Equal(0, clampedSpec.GpuLayerCount);

        var inferenceParams = LlamaSharpTranslationEngine.BuildInferenceParams();
        Assert.Equal(96, inferenceParams.MaxTokens);
        Assert.Contains("<|im_end|>", inferenceParams.AntiPrompts);
        Assert.Contains("\n\n", inferenceParams.AntiPrompts);
        Assert.Contains("<|endoftext|>", inferenceParams.AntiPrompts);
        Assert.Contains("[|endofturn|]", inferenceParams.AntiPrompts);
        Assert.Contains("<｜hy_place▁holder▁no▁2｜>", inferenceParams.AntiPrompts);
        Assert.Contains("<｜hy_User｜>", inferenceParams.AntiPrompts);

        Assert.IsType<LLama.Sampling.GreedySamplingPipeline>(inferenceParams.SamplingPipeline);

        var cleaned = LlamaSharpTranslationEngine.SanitizeTranslationOutput(
            "  안녕하세요, 여러분!<|im_end|>  ",
            inferenceParams.AntiPrompts);
        Assert.Equal("안녕하세요, 여러분!", cleaned);
    }

    [Fact]
    public void LlamaPromptSplitter_SplitsChatMlPromptsIntoStableSystemPrefixAndUserTurn()
    {
        var context = new SlidingWindowTranslationContext(maxSentences: 2);
        var turn1Prompt = context.BuildPrompt(
            SlidingWindowTranslationContext.DefaultPromptTemplate,
            DetectedLanguage.En,
            "Hello everyone!");

        context.Add("Hello everyone!", "여러분 안녕하세요!");
        var turn2Prompt = context.BuildPrompt(
            SlidingWindowTranslationContext.DefaultPromptTemplate,
            DetectedLanguage.En,
            "Welcome back!");

        var (prefix1, user1) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(turn1Prompt);
        var (prefix2, user2) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(turn2Prompt);

        // Lossless concatenation
        Assert.Equal(turn1Prompt, prefix1 + user1);
        Assert.Equal(turn2Prompt, prefix2 + user2);

        // System prefix stays 100% invariant across turns (enabling KV-cache Fork() reuse!)
        Assert.NotEmpty(prefix1);
        Assert.Equal(prefix1, prefix2);
        Assert.Contains("<|im_start|>system", prefix1);
        Assert.DoesNotContain("Hello everyone!", prefix1);
        Assert.Contains("Hello everyone!", user1);
        Assert.Contains("Recent subtitle context:", user2);
        Assert.Contains("Welcome back!", user2);

        // Plain non-ChatML fallback returns empty prefix + full prompt
        var (plainPrefix, plainTurn) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn("Translate: Hello");
        Assert.Equal(string.Empty, plainPrefix);
        Assert.Equal("Translate: Hello", plainTurn);
    }

    [Fact]
    public void LlamaPromptSplitter_SplitsExaoneAndHunyuanTemplatesIntoInvariantKvPrefix()
    {
        var context = new SlidingWindowTranslationContext(maxSentences: 2);

        // 1. Official EXAONE 4.0 template
        const string exaoneTemplate =
            "[|system|]\nTranslate the spoken {source_lang} line into natural Korean subtitles. Output ONLY the Korean translation.\n{context_block}[|endofturn|]\n[|user|]\n{source_text}\n[|endofturn|]\n[|assistant|]\n<thought>\n\n</thought>\n";
        var ex1 = context.BuildPrompt(exaoneTemplate, DetectedLanguage.En, "Good morning.");
        context.Add("Good morning.", "좋은 아침이에요.");
        var ex2 = context.BuildPrompt(exaoneTemplate, DetectedLanguage.En, "Let's go!");

        var (exP1, exU1) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(ex1);
        var (exP2, exU2) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(ex2);
        Assert.Equal(ex1, exP1 + exU1);
        Assert.Equal(ex2, exP2 + exU2);
        Assert.NotEmpty(exP1);
        Assert.Equal(exP1, exP2);
        Assert.Contains("[|system|]", exP1);
        Assert.Contains("Let's go!", exU2);

        // 2. Official Tencent HY-MT1.5 Hunyuan template
        context.Clear();
        const string hunyuanTemplate =
            "<｜hy_User｜>Translate the following {source_lang} segment into Korean, without additional explanation.\n{context_block}{source_text}<｜hy_Assistant｜>";
        var hy1 = context.BuildPrompt(hunyuanTemplate, DetectedLanguage.En, "Hold on!");
        context.Add("Hold on!", "잠깐만요!");
        var hy2 = context.BuildPrompt(hunyuanTemplate, DetectedLanguage.En, "Watch out!");

        var (hyP1, hyU1) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(hy1);
        var (hyP2, hyU2) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(hy2);
        Assert.Equal(hy1, hyP1 + hyU1);
        Assert.Equal(hy2, hyP2 + hyU2);
        Assert.NotEmpty(hyP1);
        Assert.Equal(hyP1, hyP2);
        Assert.Contains("<｜hy_User｜>", hyP1);
        Assert.Contains("Watch out!", hyU2);

        // Kakao Kanana-2-o-1.3b official no_think ChatML template
        const string kananaTemplate =
            "<|im_start|>system\nYou are a real-time video subtitle translator. Translate the spoken {source_lang} line into natural, concise Korean subtitles. Output ONLY the Korean translation with no explanations.\n{context_block}<|im_end|>\n<|im_start|>user\n{source_text}<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\n";
        var kananaTurn1 = kananaTemplate
            .Replace("{source_lang}", "English")
            .Replace("{context_block}", string.Empty)
            .Replace("{source_text}", "Good morning.");
        var kananaTurn2 = kananaTemplate
            .Replace("{source_lang}", "English")
            .Replace("{context_block}", "Recent subtitle context:\n- Good morning. => 좋은 아침이에요.\n")
            .Replace("{source_text}", "Let's go.");

        var (kanP1, kanU1) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(kananaTurn1);
        var (kanP2, kanU2) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(kananaTurn2);
        Assert.Equal(kanP1, kanP2);
        Assert.Contains("<|im_start|>system", kanP1);
        Assert.Contains("<think>\n\n</think>\n\n", kanU1);
        Assert.Contains("Let's go.", kanU2);

        // 3. Google TranslateGemma 4B official Gemma 3 template
        context.Clear();
        const string translateGemmaTemplate =
            "<start_of_turn>user\nYou are a professional {source_lang} to Korean translator. Produce only the Korean translation. Please translate the following {source_lang} text into Korean:\n\n{context_block}{source_text}<end_of_turn>\n<start_of_turn>model\n";
        var tg1 = context.BuildPrompt(translateGemmaTemplate, DetectedLanguage.Ja, "おはようございます。");
        context.Add("おはようございます。", "좋은 아침이에요.");
        var tg2 = context.BuildPrompt(translateGemmaTemplate, DetectedLanguage.Ja, "行きましょう。");

        var (tgP1, tgU1) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(tg1);
        var (tgP2, tgU2) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(tg2);
        Assert.Equal(tg1, tgP1 + tgU1);
        Assert.Equal(tg2, tgP2 + tgU2);
        Assert.NotEmpty(tgP1);
        Assert.Equal(tgP1, tgP2);
        Assert.Contains("<start_of_turn>user", tgP1);
        Assert.DoesNotContain("おはようございます。", tgP1);
        Assert.Contains("行きましょう。", tgU2);
    }

    [Fact]
    public void StreamingAntiPromptFilter_BlocksGemmaEndOfTurnToken()
    {
        Assert.Contains("<end_of_turn>", LlamaTranslationOptions.DefaultAntiPrompts);

        var filter = new StreamingAntiPromptFilter(LlamaTranslationOptions.DefaultAntiPrompts);
        var emitted1 = filter.Append("좋은 아침이에요<end_of", out var stopped1);
        Assert.False(stopped1);
        Assert.Equal("좋은 아침이에요", emitted1);

        var emitted2 = filter.Append("_turn>\n", out var stopped2);
        Assert.True(stopped2);
        Assert.Equal(string.Empty, emitted2);
        Assert.Equal(string.Empty, filter.FlushRemaining());
    }

    [Fact]
    public void StreamingAntiPromptFilter_BlocksKananaEndOfTextPadToken()
    {
        Assert.Contains("<|end_of_text|>", LlamaTranslationOptions.DefaultAntiPrompts);

        var filter = new StreamingAntiPromptFilter(LlamaTranslationOptions.DefaultAntiPrompts);
        var emitted1 = filter.Append("좋은 아침이에요<|end_of", out var stopped1);
        Assert.False(stopped1);
        Assert.Equal("좋은 아침이에요", emitted1);

        var emitted2 = filter.Append("_text|>extra", out var stopped2);
        Assert.True(stopped2);
        Assert.Equal(string.Empty, emitted2);
        Assert.Equal(string.Empty, filter.FlushRemaining());
    }

    [Fact]
    public void StreamingAntiPromptFilter_EmitsValidChunksImmediately_AndStopsCleanlyOnSplitAntiPrompt()
    {
        var filter = new StreamingAntiPromptFilter(LlamaTranslationOptions.DefaultAntiPrompts);

        // Normal Hangul chunk without anti-prompt prefix flushes immediately with zero holdback
        var emitted1 = filter.Append("안녕", out var stopped1);
        Assert.False(stopped1);
        Assert.Equal("안녕", emitted1);

        // Partial anti-prompt '<|im' is held back so raw special tokens never flash on overlay
        var emitted2 = filter.Append("하세요<|im", out var stopped2);
        Assert.False(stopped2);
        Assert.Equal("하세요", emitted2);

        // Completion of '<|im_end|>' stops cleanly without leaking any control token text
        var emitted3 = filter.Append("_end|>trailing", out var stopped3);
        Assert.True(stopped3);
        Assert.Equal(string.Empty, emitted3);
        Assert.Equal(string.Empty, filter.FlushRemaining());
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
        using var tempDir = new TempDirectoryFixture("gls-s4-test");
        var modelFile = tempDir.Combine("model.int8.onnx");
        var tokensFile = tempDir.Combine("tokens.txt");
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

        // Whisper decoder companion detection routes to Whisper engine
        var encoderFile = tempDir.Combine("turbo-encoder.int8.onnx");
        var decoderFile = tempDir.Combine("turbo-decoder.int8.onnx");
        var whisperTokens = tempDir.Combine("turbo-tokens.txt");
        await File.WriteAllTextAsync(encoderFile, "enc");
        await File.WriteAllTextAsync(decoderFile, "dec");
        await File.WriteAllTextAsync(whisperTokens, "a 0\n");

        var whisperRecord = new InstalledModelRecord(
            ModelId: "whisper-large-v3-turbo-int8",
            Category: ModelCategory.Stt,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "1.0",
            PrimaryFilePath: encoderFile,
            CompanionFilePaths: new Dictionary<string, string>
            {
                ["turbo-decoder.int8.onnx"] = decoderFile,
                ["turbo-tokens.txt"] = whisperTokens
            },
            InstalledAtUtc: DateTimeOffset.UtcNow,
            TotalSizeBytes: 10,
            ImportedViaSaf: false);

        Assert.Equal(decoderFile, DefaultEngineFactory.TryResolveWhisperDecoderPath(whisperRecord));
        Assert.Null(DefaultEngineFactory.TryResolveWhisperDecoderPath(recordWithCompanion));
        Assert.Equal(whisperTokens, DefaultEngineFactory.ResolveTokensPath(whisperRecord, descriptor));

        // Transducer (Haas-ja / ReazonSpeech) companion detection and NeMo CTC detection
        var haasEncoder = tempDir.Combine("encoder.int8.onnx");
        var haasDecoder = tempDir.Combine("decoder.int8.onnx");
        var haasJoiner = tempDir.Combine("joiner.int8.onnx");
        var haasTokens = tempDir.Combine("haas-tokens.txt");
        await File.WriteAllTextAsync(haasEncoder, "enc");
        await File.WriteAllTextAsync(haasDecoder, "dec");
        await File.WriteAllTextAsync(haasJoiner, "joi");
        await File.WriteAllTextAsync(haasTokens, "a 0\n");

        var haasRecord = new InstalledModelRecord(
            ModelId: "haas-ja-v1.0-int8",
            Category: ModelCategory.Stt,
            EngineType: ModelEngineType.SherpaOnnx,
            Version: "1.0.0-int8",
            PrimaryFilePath: haasEncoder,
            CompanionFilePaths: new Dictionary<string, string>
            {
                ["decoder.int8.onnx"] = haasDecoder,
                ["joiner.int8.onnx"] = haasJoiner,
                ["tokens.txt"] = haasTokens
            },
            InstalledAtUtc: DateTimeOffset.UtcNow,
            TotalSizeBytes: 12,
            ImportedViaSaf: false);

        var transducerPaths = DefaultEngineFactory.TryResolveTransducerPaths(haasRecord);
        Assert.NotNull(transducerPaths);
        Assert.Equal(haasDecoder, transducerPaths.Value.DecoderPath);
        Assert.Equal(haasJoiner, transducerPaths.Value.JoinerPath);
        Assert.Null(DefaultEngineFactory.TryResolveTransducerPaths(whisperRecord));

        Assert.True(DefaultEngineFactory.IsNeMoCtcModel("parakeet-tdt-ctc-0.6b-ja-int8"));
        Assert.False(DefaultEngineFactory.IsNeMoCtcModel("sense-voice-small-int8-20240717"));

        var jaOnlyDescriptor = descriptor with { Id = "haas-ja-v1.0-int8", SupportedLanguages = ["ja"] };
        var multiDescriptor = descriptor with { Id = "whisper-large-v3-turbo-int8", SupportedLanguages = ["ko", "en", "ja"] };
        Assert.Equal("ja", DefaultEngineFactory.ResolveDefaultLanguageTag(jaOnlyDescriptor));
        Assert.Null(DefaultEngineFactory.ResolveDefaultLanguageTag(multiDescriptor));

        var haasOpts = DefaultEngineFactory.ResolveTransducerOptions(haasRecord, jaOnlyDescriptor, null);
        Assert.Equal("nemo_transducer", haasOpts.ModelType);
        Assert.Equal(128, haasOpts.FeatureDim);
        Assert.Equal("ja", haasOpts.DefaultLanguageTag);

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

    [Fact]
    public void SherpaOnnxAudioBufferHelper_ReturnsSameArrayWithoutCopy_WhenExactLength()
    {
        var original = new float[1600];
        original[0] = 0.25f;
        original[^1] = -0.5f;

        var exact = SherpaOnnxAudioBufferHelper.AsExactArray(original.AsMemory());
        Assert.Same(original, exact);

        var sliced = SherpaOnnxAudioBufferHelper.AsExactArray(original.AsMemory(10, 500));
        Assert.NotSame(original, sliced);
        Assert.Equal(500, sliced.Length);
    }

    [Fact]
    public void VadWindowAccumulator_EmitsExact512SampleWindowsAcrossArbitraryFrameSizes()
    {
        var accumulator = new VadWindowAccumulator(windowSize: 512);
        var emittedCounts = 0;
        var lastFirstSample = -1f;

        // Feed five 320-sample (20ms) frames = 1,600 samples -> 3 full 512 windows (1,536) + 64 pending
        for (var frame = 0; frame < 5; frame++)
        {
            var chunk = new float[320];
            for (var i = 0; i < chunk.Length; i++)
            {
                chunk[i] = (frame * 320) + i;
            }

            emittedCounts += accumulator.Feed(chunk, window =>
            {
                Assert.Equal(512, window.Length);
                lastFirstSample = window[0];
            });
        }

        Assert.Equal(3, emittedCounts);
        Assert.Equal(64, accumulator.PendingCount);
        Assert.Equal(1024f, lastFirstSample);

        accumulator.Reset();
        Assert.Equal(0, accumulator.PendingCount);
    }
}
