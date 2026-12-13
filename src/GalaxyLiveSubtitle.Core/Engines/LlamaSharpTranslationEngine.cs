using System.Text;
using GalaxyLiveSubtitle.Core.Abstractions;
using LLama;
using LLama.Common;
using LLama.Sampling;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed record LlamaTranslationOptions(
    uint ContextSize = 1024,
    int Threads = 4,
    int MaxTokens = 160,
    float Temperature = 0.15f,
    float TopP = 0.9f,
    IReadOnlyList<string>? AntiPrompts = null,
    string? CustomVulkanLibraryPath = null)
{
    public static readonly IReadOnlyList<string> DefaultAntiPrompts =
    [
        "<|im_end|>",
        "\n\n",
        "<|endoftext|>"
    ];
}

public sealed record LlamaModelLoadSpec(
    string ModelPath,
    uint ContextSize,
    int GpuLayerCount,
    int Threads);

/// <summary>
/// 100% on-device GGUF translation engine powered by LLamaSharp 0.30.0.
/// Uses <see cref="StatelessExecutor"/> per request so short-lived KV state is released immediately
/// after each subtitle line, physically preventing multi-hour KV-cache memory leaks on mobile RAM.
/// </summary>
public sealed class LlamaSharpTranslationEngine : ITranslationEngine
{
    private readonly SemaphoreSlim _inferenceLock = new(1, 1);
    private readonly ModelParams _modelParams;
    private readonly LlamaTranslationOptions _options;
    private readonly IReadOnlyList<string> _antiPrompts;
    private LLamaWeights? _weights;
    private int _disposed;

    public LlamaSharpTranslationEngine(
        string modelId,
        string modelPath,
        int recommendedGpuLayerCount = 0,
        LlamaTranslationOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException($"GGUF translation model file not found: '{modelPath}'.", modelPath);
        }

        _options = options ?? new LlamaTranslationOptions();
        _antiPrompts = _options.AntiPrompts is { Count: > 0 }
            ? _options.AntiPrompts
            : LlamaTranslationOptions.DefaultAntiPrompts;

        var probe = LlamaVulkanBackendConfigurator.Configure(
            recommendedGpuLayerCount,
            _options.CustomVulkanLibraryPath);

        var candidateParams = BuildModelParams(modelPath, probe.EffectiveGpuLayerCount, _options);
        try
        {
            _weights = LLamaWeights.LoadFromFile(candidateParams);
            _modelParams = candidateParams;
            EffectiveGpuLayerCount = probe.EffectiveGpuLayerCount;
        }
        catch when (probe.EffectiveGpuLayerCount > 0)
        {
            // Automatic CPU ARM64 NEON fallback if Vulkan layer offload fails at weight load time
            var cpuParams = BuildModelParams(modelPath, effectiveGpuLayerCount: 0, _options);
            _weights = LLamaWeights.LoadFromFile(cpuParams);
            _modelParams = cpuParams;
            EffectiveGpuLayerCount = 0;
        }

        ModelId = modelId;
    }

    public string ModelId { get; }

    public int EffectiveGpuLayerCount { get; }

    /// <summary>
    /// Builds a pure managed model-load specification without triggering <c>LLama.Native.NativeApi</c>
    /// static initialization. Note: in LLamaSharp 0.30.0, <c>new ModelParams(path)</c> invokes
    /// <c>NativeApi.llama_max_devices()</c>, so <see cref="LlamaVulkanBackendConfigurator.Configure"/>
    /// MUST always run before <see cref="BuildModelParams"/>.
    /// </summary>
    public static LlamaModelLoadSpec BuildModelLoadSpec(
        string modelPath,
        int effectiveGpuLayerCount,
        LlamaTranslationOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        var opts = options ?? new LlamaTranslationOptions();

        return new LlamaModelLoadSpec(
            ModelPath: modelPath,
            ContextSize: opts.ContextSize,
            GpuLayerCount: Math.Max(0, effectiveGpuLayerCount),
            Threads: opts.Threads);
    }

    public static ModelParams BuildModelParams(
        string modelPath,
        int effectiveGpuLayerCount,
        LlamaTranslationOptions? options = null)
    {
        var spec = BuildModelLoadSpec(modelPath, effectiveGpuLayerCount, options);

        return new ModelParams(spec.ModelPath)
        {
            ContextSize = spec.ContextSize,
            GpuLayerCount = spec.GpuLayerCount,
            Threads = spec.Threads
        };
    }

    public static InferenceParams BuildInferenceParams(LlamaTranslationOptions? options = null)
    {
        var opts = options ?? new LlamaTranslationOptions();
        var antiPrompts = opts.AntiPrompts is { Count: > 0 }
            ? opts.AntiPrompts
            : LlamaTranslationOptions.DefaultAntiPrompts;

        return new InferenceParams
        {
            MaxTokens = opts.MaxTokens,
            AntiPrompts = antiPrompts,
            SamplingPipeline = new DefaultSamplingPipeline
            {
                Temperature = opts.Temperature,
                TopP = opts.TopP
            }
        };
    }

    public static string SanitizeTranslationOutput(string rawOutput, IReadOnlyList<string> antiPrompts)
    {
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return string.Empty;
        }

        var cleaned = rawOutput.Trim();
        foreach (var stop in antiPrompts)
        {
            if (string.IsNullOrEmpty(stop))
            {
                continue;
            }

            var idx = cleaned.IndexOf(stop, StringComparison.Ordinal);
            if (idx >= 0)
            {
                cleaned = cleaned[..idx].Trim();
            }
        }

        return cleaned;
    }

    public async Task<string> TranslateAsync(string prompt, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ct.ThrowIfCancellationRequested();

        await _inferenceLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_weights is null || Volatile.Read(ref _disposed) != 0, this);

            var executor = new StatelessExecutor(_weights, _modelParams)
            {
                ApplyTemplate = false
            };

            var inferenceParams = BuildInferenceParams(_options);
            var sb = new StringBuilder(128);

            await foreach (var token in executor.InferAsync(prompt, inferenceParams, ct).ConfigureAwait(false))
            {
                sb.Append(token);
            }

            return SanitizeTranslationOutput(sb.ToString(), _antiPrompts);
        }
        finally
        {
            _inferenceLock.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _inferenceLock.Wait();
        try
        {
            _weights?.Dispose();
            _weights = null;
        }
        finally
        {
            _inferenceLock.Release();
            _inferenceLock.Dispose();
        }
    }
}
