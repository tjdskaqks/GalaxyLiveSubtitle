using GalaxyLiveSubtitle.Core.Abstractions;
using SherpaOnnx;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed record SherpaOnnxNeMoCtcOptions(
    int SampleRate = 16_000,
    int FeatureDim = 80,
    int NumThreads = 4,
    string Provider = "cpu",
    string? DefaultLanguageTag = null);

/// <summary>
/// On-device NVIDIA NeMo CTC STT adapter via Sherpa-ONNX (e.g. Parakeet TDT-CTC 0.6B Japanese INT8
/// exported with CTC decoding and built-in Japanese punctuation).
/// </summary>
public sealed class SherpaOnnxNeMoCtcSttEngine : ISttEngine
{
    private readonly Lock _lock = new();
    private readonly int _sampleRate;
    private readonly string? _defaultLanguageTag;
    private OfflineRecognizer? _recognizer;
    private int _disposed;

    public SherpaOnnxNeMoCtcSttEngine(
        string modelId,
        string modelPath,
        string tokensPath,
        SherpaOnnxNeMoCtcOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokensPath);

        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException($"NeMo CTC ONNX model file not found: '{modelPath}'.", modelPath);
        }

        if (!File.Exists(tokensPath))
        {
            throw new FileNotFoundException($"NeMo CTC tokens.txt file not found: '{tokensPath}'.", tokensPath);
        }

        var opts = options ?? new SherpaOnnxNeMoCtcOptions();
        var config = BuildConfig(modelPath, tokensPath, opts);

        ModelId = modelId;
        _sampleRate = opts.SampleRate;
        _defaultLanguageTag = string.IsNullOrWhiteSpace(opts.DefaultLanguageTag)
            ? null
            : opts.DefaultLanguageTag.Trim();
        _recognizer = new OfflineRecognizer(config);
    }

    public string ModelId { get; }

    public static OfflineRecognizerConfig BuildConfig(
        string modelPath,
        string tokensPath,
        SherpaOnnxNeMoCtcOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokensPath);

        var opts = options ?? new SherpaOnnxNeMoCtcOptions();
        var config = new OfflineRecognizerConfig();

        config.FeatConfig.SampleRate = opts.SampleRate;
        config.FeatConfig.FeatureDim = opts.FeatureDim;

        config.ModelConfig.Tokens = tokensPath;
        config.ModelConfig.NumThreads = opts.NumThreads;
        config.ModelConfig.Provider = opts.Provider;
        config.ModelConfig.NeMoCtc.Model = modelPath;

        return config;
    }

    public Task<SttTranscriptionResult> TranscribeAsync(
        ReadOnlyMemory<float> samples16kMono,
        CancellationToken ct = default)
        => TranscribeAsync(samples16kMono, languageHint: null, ct);

    public Task<SttTranscriptionResult> TranscribeAsync(
        ReadOnlyMemory<float> samples16kMono,
        string? languageHint,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ct.ThrowIfCancellationRequested();

        if (samples16kMono.IsEmpty)
        {
            return Task.FromResult(new SttTranscriptionResult(string.Empty, _defaultLanguageTag));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_recognizer is null, this);

                using var stream = _recognizer.CreateStream();
                stream.AcceptWaveform(_sampleRate, SherpaOnnxAudioBufferHelper.AsExactArray(samples16kMono));
                _recognizer.Decode(stream);

                var rawText = stream.Result?.Text?.Trim() ?? string.Empty;
                var effectiveLang = !string.IsNullOrWhiteSpace(languageHint)
                    ? languageHint.Trim()
                    : _defaultLanguageTag;
                return new SttTranscriptionResult(rawText, effectiveLang);
            }
        }, ct);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_lock)
        {
            _recognizer?.Dispose();
            _recognizer = null;
        }
    }
}
