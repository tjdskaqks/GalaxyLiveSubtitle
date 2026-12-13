using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed class DefaultEngineFactory : IEngineFactory
{
    private readonly SherpaOnnxVadOptions? _vadOptions;
    private readonly SherpaOnnxSenseVoiceOptions? _sttOptions;
    private readonly LlamaTranslationOptions? _translationOptions;

    public DefaultEngineFactory(
        SherpaOnnxVadOptions? vadOptions = null,
        SherpaOnnxSenseVoiceOptions? sttOptions = null,
        LlamaTranslationOptions? translationOptions = null)
    {
        _vadOptions = vadOptions;
        _sttOptions = sttOptions;
        _translationOptions = translationOptions;
    }

    public Task<IVadEngine> CreateVadEngineAsync(
        InstalledModelRecord model,
        ModelDescriptor descriptor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(descriptor);

        if (model.Category != ModelCategory.Vad)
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

        if (model.Category is not (ModelCategory.Stt or ModelCategory.Omni))
        {
            throw new ArgumentException($"Expected STT or Omni model category, got '{model.Category}'.", nameof(model));
        }

        if (model.EngineType != ModelEngineType.SherpaOnnx)
        {
            throw new NotSupportedException($"Unsupported STT engine type '{model.EngineType}'. Expected '{ModelEngineType.SherpaOnnx}'.");
        }

        var tokensPath = ResolveTokensPath(model, descriptor);

        return Task.Run<ISttEngine>(() =>
        {
            ct.ThrowIfCancellationRequested();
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

        if (model.Category is not (ModelCategory.Mt or ModelCategory.Omni))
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
}
