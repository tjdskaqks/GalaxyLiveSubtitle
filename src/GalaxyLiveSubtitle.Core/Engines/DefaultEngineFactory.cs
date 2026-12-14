using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed class DefaultEngineFactory : IEngineFactory
{
    private readonly SherpaOnnxVadOptions? _vadOptions;
    private readonly SherpaOnnxSenseVoiceOptions? _sttOptions;
    private readonly SherpaOnnxWhisperOptions? _whisperOptions;
    private readonly SherpaOnnxTransducerOptions? _transducerOptions;
    private readonly SherpaOnnxNeMoCtcOptions? _nemoCtcOptions;
    private readonly LlamaTranslationOptions? _translationOptions;

    public DefaultEngineFactory(
        SherpaOnnxVadOptions? vadOptions = null,
        SherpaOnnxSenseVoiceOptions? sttOptions = null,
        LlamaTranslationOptions? translationOptions = null,
        SherpaOnnxWhisperOptions? whisperOptions = null,
        SherpaOnnxTransducerOptions? transducerOptions = null,
        SherpaOnnxNeMoCtcOptions? nemoCtcOptions = null)
    {
        _vadOptions = vadOptions;
        _sttOptions = sttOptions;
        _translationOptions = translationOptions;
        _whisperOptions = whisperOptions;
        _transducerOptions = transducerOptions;
        _nemoCtcOptions = nemoCtcOptions;
    }

    public Task<IVadEngine> CreateVadEngineAsync(
        InstalledModelRecord model,
        ModelDescriptor descriptor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(descriptor);

        if (!model.Category.IsValidForRole(ModelCategory.Vad))
        {
            throw new ArgumentException($"Expected VAD model category, got '{model.Category}'.", nameof(model));
        }

        if (model.EngineType != ModelEngineType.SherpaOnnx)
        {
            throw new NotSupportedException($"Unsupported VAD engine type '{model.EngineType}'. Expected '{ModelEngineType.SherpaOnnx}'.");
        }

        return Task.Run<IVadEngine>(() =>
        {
            ct.ThrowIfCancellationRequested();
            return new SherpaOnnxVadEngine(model.ModelId, model.PrimaryFilePath, _vadOptions);
        }, ct);
    }

    public Task<ISttEngine> CreateSttEngineAsync(
        InstalledModelRecord model,
        ModelDescriptor descriptor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(descriptor);

        if (!model.Category.IsValidForRole(ModelCategory.Stt))
        {
            throw new ArgumentException($"Expected STT or Omni model category, got '{model.Category}'.", nameof(model));
        }

        if (model.EngineType != ModelEngineType.SherpaOnnx)
        {
            throw new NotSupportedException($"Unsupported STT engine type '{model.EngineType}'. Expected '{ModelEngineType.SherpaOnnx}'.");
        }

        var tokensPath = ResolveTokensPath(model, descriptor);
        var transducerPaths = TryResolveTransducerPaths(model);
        var whisperDecoderPath = transducerPaths is null ? TryResolveWhisperDecoderPath(model) : null;
        var isNeMoCtc = transducerPaths is null && whisperDecoderPath is null && IsNeMoCtcModel(model.ModelId);

        return Task.Run<ISttEngine>(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (transducerPaths is { } transducer)
            {
                var transducerOpts = ResolveTransducerOptions(model, descriptor, _transducerOptions);
                return new SherpaOnnxTransducerSttEngine(
                    model.ModelId,
                    model.PrimaryFilePath,
                    transducer.DecoderPath,
                    transducer.JoinerPath,
                    tokensPath,
                    transducerOpts);
            }

            if (!string.IsNullOrWhiteSpace(whisperDecoderPath))
            {
                return new SherpaOnnxWhisperSttEngine(
                    model.ModelId,
                    model.PrimaryFilePath,
                    whisperDecoderPath,
                    tokensPath,
                    _whisperOptions);
            }

            if (isNeMoCtc)
            {
                var baseCtc = _nemoCtcOptions ?? new SherpaOnnxNeMoCtcOptions();
                var defaultLang = ResolveDefaultLanguageTag(descriptor) ?? baseCtc.DefaultLanguageTag;
                var ctcOpts = baseCtc with { DefaultLanguageTag = defaultLang };
                return new SherpaOnnxNeMoCtcSttEngine(
                    model.ModelId,
                    model.PrimaryFilePath,
                    tokensPath,
                    ctcOpts);
            }

            return new SherpaOnnxSenseVoiceSttEngine(
                model.ModelId,
                model.PrimaryFilePath,
                tokensPath,
                _sttOptions);
        }, ct);
    }

    public Task<ITranslationEngine> CreateTranslationEngineAsync(
        InstalledModelRecord model,
        ModelDescriptor descriptor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(descriptor);

        if (!model.Category.IsValidForRole(ModelCategory.Mt))
        {
            throw new ArgumentException($"Expected MT or Omni model category, got '{model.Category}'.", nameof(model));
        }

        if (model.EngineType != ModelEngineType.LlamaCpp)
        {
            throw new NotSupportedException($"Unsupported MT engine type '{model.EngineType}'. Expected '{ModelEngineType.LlamaCpp}'.");
        }

        return Task.Run<ITranslationEngine>(() =>
        {
            ct.ThrowIfCancellationRequested();
            return new LlamaSharpTranslationEngine(
                model.ModelId,
                model.PrimaryFilePath,
                descriptor.RecommendedGpuLayerCount,
                _translationOptions);
        }, ct);
    }

    public static string ResolveTokensPath(InstalledModelRecord model, ModelDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(descriptor);

        if (model.CompanionFilePaths is { Count: > 0 })
        {
            foreach (var (fileName, path) in model.CompanionFilePaths)
            {
                if (fileName.Equals("tokens.txt", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith("tokens.txt", StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(path))
                    {
                        return path;
                    }
                }
            }
        }

        var directory = Path.GetDirectoryName(model.PrimaryFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var siblingTokens = Path.Combine(directory, "tokens.txt");
            if (File.Exists(siblingTokens))
            {
                return siblingTokens;
            }
        }

        throw new FileNotFoundException(
            $"Companion 'tokens.txt' file for STT model '{model.ModelId}' was not found in CompanionFilePaths or alongside '{model.PrimaryFilePath}'.");
    }

    public static (string DecoderPath, string JoinerPath)? TryResolveTransducerPaths(InstalledModelRecord model)
    {
        ArgumentNullException.ThrowIfNull(model);

        string? decoderPath = null;
        string? joinerPath = null;

        if (model.CompanionFilePaths is { Count: > 0 })
        {
            foreach (var (fileName, path) in model.CompanionFilePaths)
            {
                if (!fileName.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                {
                    continue;
                }

                if (decoderPath is null && fileName.Contains("decoder", StringComparison.OrdinalIgnoreCase))
                {
                    decoderPath = path;
                }
                else if (joinerPath is null && fileName.Contains("joiner", StringComparison.OrdinalIgnoreCase))
                {
                    joinerPath = path;
                }
            }
        }

        return decoderPath is not null && joinerPath is not null
            ? (decoderPath, joinerPath)
            : null;
    }

    public static bool IsNeMoCtcModel(string modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return false;
        }

        return modelId.Contains("parakeet", StringComparison.OrdinalIgnoreCase)
               || modelId.Contains("nemo-ctc", StringComparison.OrdinalIgnoreCase)
               || modelId.Contains("tdt-ctc", StringComparison.OrdinalIgnoreCase);
    }

    public static string? ResolveDefaultLanguageTag(ModelDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (descriptor.SupportedLanguages is not { Count: > 0 })
        {
            return null;
        }

        var hasJa = descriptor.SupportedLanguages.Any(static l => l.Equals("ja", StringComparison.OrdinalIgnoreCase));
        var hasKo = descriptor.SupportedLanguages.Any(static l => l.Equals("ko", StringComparison.OrdinalIgnoreCase));
        return hasJa && !hasKo ? "ja" : null;
    }

    public static SherpaOnnxTransducerOptions ResolveTransducerOptions(
        InstalledModelRecord model,
        ModelDescriptor descriptor,
        SherpaOnnxTransducerOptions? baseOptions)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(descriptor);

        var opts = baseOptions ?? new SherpaOnnxTransducerOptions();
        var isHaas = model.ModelId.Contains("haas", StringComparison.OrdinalIgnoreCase);
        var isNemo = isHaas || model.ModelId.Contains("nemo", StringComparison.OrdinalIgnoreCase);

        var modelType = isNemo ? "nemo_transducer" : string.Empty;
        var featureDim = isHaas ? 128 : 80;
        var defaultLang = ResolveDefaultLanguageTag(descriptor) ?? opts.DefaultLanguageTag;

        return opts with
        {
            ModelType = modelType,
            FeatureDim = featureDim,
            DefaultLanguageTag = defaultLang
        };
    }

    public static string? TryResolveWhisperDecoderPath(InstalledModelRecord model)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (model.CompanionFilePaths is { Count: > 0 })
        {
            foreach (var (fileName, path) in model.CompanionFilePaths)
            {
                if (fileName.Contains("decoder", StringComparison.OrdinalIgnoreCase) &&
                    fileName.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(path))
                {
                    return path;
                }
            }
        }

        return null;
    }
}
