using System.Runtime.CompilerServices;
using System.Text;
using GalaxyLiveSubtitle.Core.Abstractions;
using LLama;
using LLama.Batched;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed record LlamaTranslationOptions(
    uint ContextSize = 512,
    int Threads = 4,
    int MaxTokens = 96,
    float Temperature = 0.15f,
    float TopP = 0.9f,
    IReadOnlyList<string>? AntiPrompts = null,
    string? CustomVulkanLibraryPath = null,
    bool UseGreedySampling = true,
    uint BatchSize = 128,
    uint UBatchSize = 128,
    int? BatchThreads = null,
    uint SeqMax = 2,
    bool UseFlashAttention = true,
    bool UseUnifiedKvCache = true)
{
    public static readonly IReadOnlyList<string> DefaultAntiPrompts =
    [
        "<|im_end|>",
        "[|endofturn|]",
        "<｜hy_place▁holder▁no▁2｜>",
        "<｜hy_User｜>",
        "<end_of_turn>",
        "\n\n",
        "<|endoftext|>",
        "<|end_of_text|>"
    ];
}

public sealed record LlamaModelLoadSpec(
    string ModelPath,
    uint ContextSize,
    int GpuLayerCount,
    int Threads,
    uint BatchSize = 128,
    uint UBatchSize = 128,
    int BatchThreads = 4,
    uint SeqMax = 2,
    bool FlashAttention = true,
    bool KvUnified = true);

/// <summary>
/// Pure managed helper that splits ChatML, EXAONE 4.0, and Tencent Hunyuan (HY-MT1.5) prompts into an
/// invariant instruction prefix (pinned once in KV cache) and a per-utterance user turn suffix
/// (forked via zero-copy <see cref="Conversation.Fork"/>).
/// </summary>
public static class LlamaPromptSplitter
{
    private const string ChatMlUserMarker = "<|im_start|>user";
    private const string ChatMlEndMarker = "<|im_end|>";
    private const string ExaoneUserMarker = "[|user|]";
    private const string ExaoneEndMarker = "[|endofturn|]";
    private const string HunyuanUserMarker = "<｜hy_User｜>";
    private const string GemmaUserMarker = "<start_of_turn>user";
    private const string ContextHeaderMarker = "Recent subtitle context:";

    public static (string SystemPrefix, string UserTurnPrompt) SplitSystemPrefixAndUserTurn(string fullPrompt)
    {
        if (string.IsNullOrEmpty(fullPrompt))
        {
            return (string.Empty, string.Empty);
        }

        if (TrySplitRoleTaggedPrompt(fullPrompt, ChatMlUserMarker, ChatMlEndMarker, out var chatPrefix, out var chatTurn))
        {
            return (chatPrefix, chatTurn);
        }

        if (TrySplitRoleTaggedPrompt(fullPrompt, ExaoneUserMarker, ExaoneEndMarker, out var exaonePrefix, out var exaoneTurn))
        {
            return (exaonePrefix, exaoneTurn);
        }

        if (fullPrompt.StartsWith(HunyuanUserMarker, StringComparison.Ordinal))
        {
            var firstNewLine = fullPrompt.IndexOf('\n');
            if (firstNewLine > HunyuanUserMarker.Length && firstNewLine + 1 < fullPrompt.Length)
            {
                var splitIndex = firstNewLine + 1;
                return (fullPrompt[..splitIndex], fullPrompt[splitIndex..]);
            }
        }

        if (fullPrompt.StartsWith(GemmaUserMarker, StringComparison.Ordinal))
        {
            var doubleNewLine = fullPrompt.IndexOf("\n\n", GemmaUserMarker.Length, StringComparison.Ordinal);
            if (doubleNewLine > GemmaUserMarker.Length && doubleNewLine + 2 < fullPrompt.Length)
            {
                var splitIndex = doubleNewLine + 2;
                return (fullPrompt[..splitIndex], fullPrompt[splitIndex..]);
            }
        }

        return (string.Empty, fullPrompt);
    }

    private static bool TrySplitRoleTaggedPrompt(
        string fullPrompt,
        string userTurnMarker,
        string endOfTurnMarker,
        out string systemPrefix,
        out string userTurnPrompt)
    {
        var userIdx = fullPrompt.IndexOf(userTurnMarker, StringComparison.Ordinal);
        if (userIdx <= 0)
        {
            systemPrefix = string.Empty;
            userTurnPrompt = string.Empty;
            return false;
        }

        // If sliding-window context sits inside the system block before the user turn marker,
        // split before the context header so the static instruction prefix stays 100% invariant across turns.
        var contextIdx = fullPrompt.IndexOf(ContextHeaderMarker, 0, userIdx, StringComparison.Ordinal);
        if (contextIdx > 0)
        {
            systemPrefix = fullPrompt[..contextIdx];
            userTurnPrompt = fullPrompt[contextIdx..];
            return true;
        }

        // Align turn 1 (empty context) with turn 2+ by splitting right before the closing turn marker
        // preceding the user marker so both turns share the exact same KV-cached prefix bytes.
        var endIdx = fullPrompt.LastIndexOf(endOfTurnMarker, userIdx, StringComparison.Ordinal);
        if (endIdx > 0)
        {
            var betweenStart = endIdx + endOfTurnMarker.Length;
            if (fullPrompt.AsSpan(betweenStart, userIdx - betweenStart).IsWhiteSpace())
            {
                systemPrefix = fullPrompt[..endIdx];
                userTurnPrompt = fullPrompt[endIdx..];
                return true;
            }
        }

        systemPrefix = fullPrompt[..userIdx];
        userTurnPrompt = fullPrompt[userIdx..];
        return true;
    }
}

/// <summary>
/// Pure managed streaming anti-prompt filter that flushes valid UTF-8 chunks immediately with zero latency
/// holdback unless the trailing suffix partially matches a configured stop sequence.
/// </summary>
public sealed class StreamingAntiPromptFilter
{
    private readonly IReadOnlyList<string> _antiPrompts;
    private readonly StringBuilder _pending = new(64);

    public StreamingAntiPromptFilter(IReadOnlyList<string>? antiPrompts)
    {
        _antiPrompts = antiPrompts is { Count: > 0 }
            ? antiPrompts
            : LlamaTranslationOptions.DefaultAntiPrompts;
    }

    public string Append(string text, out bool stopped)
    {
        stopped = false;
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        _pending.Append(text);
        var current = _pending.ToString();

        var earliestStop = -1;
        foreach (var stop in _antiPrompts)
        {
            if (string.IsNullOrEmpty(stop))
            {
                continue;
            }

            var idx = current.IndexOf(stop, StringComparison.Ordinal);
            if (idx >= 0 && (earliestStop < 0 || idx < earliestStop))
            {
                earliestStop = idx;
            }
        }

        if (earliestStop >= 0)
        {
            stopped = true;
            _pending.Clear();
            return earliestStop == 0 ? string.Empty : current[..earliestStop];
        }

        var holdback = ComputePotentialSuffixHoldback(current);
        var flushLen = current.Length - holdback;
        if (flushLen <= 0)
        {
            return string.Empty;
        }

        _pending.Remove(0, flushLen);
        return current[..flushLen];
    }

    public string FlushRemaining()
    {
        if (_pending.Length == 0)
        {
            return string.Empty;
        }

        var remaining = _pending.ToString();
        _pending.Clear();
        return LlamaSharpTranslationEngine.SanitizeTranslationOutput(remaining, _antiPrompts);
    }

    private int ComputePotentialSuffixHoldback(string current)
    {
        var maxHoldback = 0;
        var span = current.AsSpan();

        foreach (var stop in _antiPrompts)
        {
            if (string.IsNullOrEmpty(stop) || stop.Length <= 1)
            {
                continue;
            }

            var maxPossible = Math.Min(span.Length, stop.Length - 1);
            for (var len = maxPossible; len > maxHoldback; len--)
            {
                if (span[^len..].SequenceEqual(stop.AsSpan(0, len)))
                {
                    maxHoldback = len;
                    break;
                }
            }
        }

        return maxHoldback;
    }
}

/// <summary>
/// 100% on-device GGUF translation engine powered by LLamaSharp 0.30.0 <see cref="BatchedExecutor"/>.
/// Pins the invariant system prompt once in KV cache and uses zero-copy <see cref="Conversation.Fork"/>
/// per utterance with <see cref="GreedySamplingPipeline"/> and <see cref="StreamingTokenDecoder"/> for
/// UTF-8-safe Hangul token streaming and deterministic KV slot reclamation.
/// </summary>
public sealed class LlamaSharpTranslationEngine : IStreamingTranslationEngine
{
    private readonly SemaphoreSlim _inferenceLock = new(1, 1);
    private readonly ModelParams _modelParams;
    private readonly LlamaTranslationOptions _options;
    private readonly IReadOnlyList<string> _antiPrompts;

    private LLamaWeights? _weights;
    private BatchedExecutor? _executor;
    private Conversation? _basePrefixConversation;
    private string? _cachedSystemPrefix;
    private int _maxTokens;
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
        _maxTokens = Math.Max(1, _options.MaxTokens);
        _antiPrompts = _options.AntiPrompts is { Count: > 0 }
            ? _options.AntiPrompts
            : LlamaTranslationOptions.DefaultAntiPrompts;

        var probe = LlamaVulkanBackendConfigurator.Configure(
            recommendedGpuLayerCount,
            _options.CustomVulkanLibraryPath);

        (_weights, _executor, _modelParams, EffectiveGpuLayerCount) =
            LoadWeightsAndExecutorWithFallback(modelPath, probe.EffectiveGpuLayerCount, _options);
        ModelId = modelId;
    }

    private static (LLamaWeights Weights, BatchedExecutor Executor, ModelParams Params, int EffectiveGpuLayers)
        LoadWeightsAndExecutorWithFallback(
            string modelPath,
            int requestedGpuLayers,
            LlamaTranslationOptions options)
    {
        var candidates = new List<(int GpuLayers, LlamaTranslationOptions Opts)>
        {
            (requestedGpuLayers, options)
        };

        if (requestedGpuLayers > 0)
        {
            candidates.Add((0, options));
        }

        if (options.UseFlashAttention || options.UseUnifiedKvCache)
        {
            candidates.Add((0, options with { UseFlashAttention = false, UseUnifiedKvCache = false }));
        }

        Exception? lastError = null;
        foreach (var (gpuLayers, candidateOptions) in candidates)
        {
            LLamaWeights? weights = null;
            try
            {
                var modelParams = BuildModelParams(modelPath, gpuLayers, candidateOptions);
                weights = LLamaWeights.LoadFromFile(modelParams);
                var executor = new BatchedExecutor(weights, modelParams);
                return (weights, executor, modelParams, Math.Max(0, gpuLayers));
            }
            catch (Exception ex)
            {
                weights?.Dispose();
                lastError = ex;
            }
        }

        throw lastError ?? new InvalidOperationException($"Failed to load GGUF model '{modelPath}'.");
    }

    public string ModelId { get; }

    public int EffectiveGpuLayerCount { get; }

    public int MaxTokens => Volatile.Read(ref _maxTokens);

    public void SetMaxTokens(int maxTokens)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTokens);
        Volatile.Write(ref _maxTokens, maxTokens);
    }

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
        var threads = Math.Max(1, opts.Threads);
        var batchThreads = opts.BatchThreads.HasValue
            ? Math.Max(1, opts.BatchThreads.Value)
            : Math.Clamp(Environment.ProcessorCount >= 8 ? 6 : 4, threads, 6);
        var batchSize = Math.Clamp(opts.BatchSize, 32u, Math.Max(32u, opts.ContextSize));
        var uBatchSize = Math.Clamp(opts.UBatchSize, 32u, batchSize);
        var seqMax = Math.Max(2u, opts.SeqMax);

        return new LlamaModelLoadSpec(
            ModelPath: modelPath,
            ContextSize: opts.ContextSize,
            GpuLayerCount: Math.Max(0, effectiveGpuLayerCount),
            Threads: threads,
            BatchSize: batchSize,
            UBatchSize: uBatchSize,
            BatchThreads: batchThreads,
            SeqMax: seqMax,
            FlashAttention: opts.UseFlashAttention,
            KvUnified: opts.UseUnifiedKvCache);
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
            Threads = spec.Threads,
            BatchThreads = spec.BatchThreads,
            BatchSize = spec.BatchSize,
            UBatchSize = spec.UBatchSize,
            SeqMax = spec.SeqMax,
            FlashAttention = spec.FlashAttention,
            KVUnified = spec.KvUnified ? true : null
        };
    }

    /// <summary>
    /// Computes an adaptive per-utterance token cap proportional to the source utterance length so
    /// short 2-10 character lines cannot waste time in runaway decode loops while long sentences retain full budget.
    /// </summary>
    public static int ComputeDynamicMaxTokens(string userTurnPrompt, int configuredMaxTokens)
    {
        var maxCap = Math.Max(1, configuredMaxTokens);
        if (string.IsNullOrWhiteSpace(userTurnPrompt))
        {
            return maxCap;
        }

        // Isolate the actual source line when sliding-window context or ChatML/Gemma/EXAONE markers are present.
        var span = userTurnPrompt.AsSpan();
        var userMarkerIdx = span.LastIndexOf("<|im_start|>user".AsSpan(), StringComparison.Ordinal);
        if (userMarkerIdx >= 0)
        {
            span = span[(userMarkerIdx + "<|im_start|>user".Length)..];
        }
        else
        {
            var exaoneUserIdx = span.LastIndexOf("[|user|]".AsSpan(), StringComparison.Ordinal);
            if (exaoneUserIdx >= 0)
            {
                span = span[(exaoneUserIdx + "[|user|]".Length)..];
            }
            else
            {
                var lastNewline = span.LastIndexOf('\n');
                if (lastNewline >= 0 && lastNewline + 1 < span.Length)
                {
                    span = span[(lastNewline + 1)..];
                }
            }
        }

        var endIdx = span.IndexOf("<|im_end|>".AsSpan(), StringComparison.Ordinal);
        if (endIdx < 0) endIdx = span.IndexOf("[|endofturn|]".AsSpan(), StringComparison.Ordinal);
        if (endIdx < 0) endIdx = span.IndexOf("<｜hy_Assistant｜>".AsSpan(), StringComparison.Ordinal);
        if (endIdx < 0) endIdx = span.IndexOf("<end_of_turn>".AsSpan(), StringComparison.Ordinal);
        if (endIdx >= 0)
        {
            span = span[..endIdx];
        }

        var effectiveChars = span.Trim().Length;
        if (effectiveChars <= 0)
        {
            return Math.Min(28, maxCap);
        }

        var dynamicBudget = (int)Math.Ceiling(effectiveChars * 2.5) + 20;
        var minFloor = Math.Min(28, maxCap);
        return Math.Clamp(dynamicBudget, minFloor, maxCap);
    }

    public async Task PrewarmSystemPrefixAsync(string systemPrefix, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(systemPrefix) || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        await _inferenceLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_weights is null || _executor is null || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            await EnsurePinnedPrefixAsync(systemPrefix, ct).ConfigureAwait(false);
        }
        finally
        {
            _inferenceLock.Release();
        }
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
            SamplingPipeline = BuildSamplingPipeline(opts)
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

        var (systemPrefix, userTurnPrompt) = LlamaPromptSplitter.SplitSystemPrefixAndUserTurn(prompt);
        var sb = new StringBuilder(128);

        await foreach (var chunk in TranslateStreamingAsync(systemPrefix, userTurnPrompt, ct).ConfigureAwait(false))
        {
            sb.Append(chunk);
        }

        return SanitizeTranslationOutput(sb.ToString(), _antiPrompts);
    }

    public async IAsyncEnumerable<string> TranslateStreamingAsync(
        string systemPrefix,
        string userTurnPrompt,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(userTurnPrompt);
        ct.ThrowIfCancellationRequested();

        await _inferenceLock.WaitAsync(ct).ConfigureAwait(false);
        Conversation? turn = null;
        try
        {
            ObjectDisposedException.ThrowIf(
                _weights is null || _executor is null || Volatile.Read(ref _disposed) != 0,
                this);

            if (!string.IsNullOrEmpty(systemPrefix))
            {
                await EnsurePinnedPrefixAsync(systemPrefix, ct).ConfigureAwait(false);
                turn = _basePrefixConversation!.Fork();
                turn.Prompt(userTurnPrompt, addBos: false, special: true);
            }
            else
            {
                turn = _executor.Create();
                turn.Prompt(userTurnPrompt, addBos: true, special: true);
            }

            using var sampler = BuildSamplingPipeline(_options);
            var decoder = new StreamingTokenDecoder(_executor.Context);
            var filter = new StreamingAntiPromptFilter(_antiPrompts);
            var vocab = _weights.Vocab;

            var maxTokens = ComputeDynamicMaxTokens(userTurnPrompt, Volatile.Read(ref _maxTokens));
            for (var i = 0; i < maxTokens; i++)
            {
                ct.ThrowIfCancellationRequested();

                var decodeResult = await _executor.Infer(ct).ConfigureAwait(false);
                if (decodeResult == DecodeResult.NoKvSlot || decodeResult != DecodeResult.Ok)
                {
                    break;
                }

                var token = turn.Sample(sampler);
                if (token.IsEndOfGeneration(vocab))
                {
                    break;
                }

                decoder.Add(token);
                var decodedPiece = decoder.Read();
                if (!string.IsNullOrEmpty(decodedPiece))
                {
                    var safeChunk = filter.Append(decodedPiece, out var stopped);
                    if (!string.IsNullOrEmpty(safeChunk))
                    {
                        yield return safeChunk;
                    }

                    if (stopped)
                    {
                        break;
                    }
                }

                turn.Prompt(token);
            }

            var remaining = filter.FlushRemaining();
            if (!string.IsNullOrEmpty(remaining))
            {
                yield return remaining;
            }
        }
        finally
        {
            // Immediately release child sequence KV slots on completion, cancellation, or error (0% leak).
            turn?.Dispose();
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
            _basePrefixConversation?.Dispose();
            _basePrefixConversation = null;
            _cachedSystemPrefix = null;

            _executor?.Dispose();
            _executor = null;

            _weights?.Dispose();
            _weights = null;
        }
        finally
        {
            _inferenceLock.Release();
            _inferenceLock.Dispose();
        }
    }

    private async Task EnsurePinnedPrefixAsync(string systemPrefix, CancellationToken ct)
    {
        if (_basePrefixConversation is { IsDisposed: false } &&
            string.Equals(_cachedSystemPrefix, systemPrefix, StringComparison.Ordinal))
        {
            return;
        }

        _basePrefixConversation?.Dispose();
        _basePrefixConversation = null;
        _cachedSystemPrefix = null;

        var prefixConv = _executor!.Create();
        try
        {
            prefixConv.Prompt(systemPrefix, addBos: true, special: true);
            var decodeResult = await _executor.Infer(ct).ConfigureAwait(false);
            if (decodeResult != DecodeResult.Ok)
            {
                throw new InvalidOperationException(
                    $"Failed to prefill pinned system KV prefix (DecodeResult={decodeResult}).");
            }

            _basePrefixConversation = prefixConv;
            _cachedSystemPrefix = systemPrefix;
        }
        catch
        {
            prefixConv.Dispose();
            throw;
        }
    }

    private static ISamplingPipeline BuildSamplingPipeline(LlamaTranslationOptions opts)
        => opts.UseGreedySampling
            ? new GreedySamplingPipeline()
            : new DefaultSamplingPipeline
            {
                Temperature = opts.Temperature,
                TopP = opts.TopP
            };
}
