using GalaxyLiveSubtitle.Core.Abstractions;
using SherpaOnnx;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed record SherpaOnnxTransducerOptions(
    int SampleRate = 16_000,
    int FeatureDim = 80,
    string ModelType = "",
    string DecodingMethod = "greedy_search",
    int NumThreads = 4,
    string Provider = "cpu",
    string? DefaultLanguageTag = null);

/// <summary>
/// On-device offline Transducer STT adapter via Sherpa-ONNX supporting both NeMo TDT/RNN-T models
/// (such as Haas-ja v1.0 with <c>ModelType = "nemo_transducer"</c> and 128-dim mel features) and
/// Next-gen Kaldi Zipformer2 RNN-T models (such as ReazonSpeech k2 v2 JA-EN).
/// </summary>
public sealed class SherpaOnnxTransducerSttEngine : ISttEngine
{
    private readonly Lock _lock = new();
    private readonly int _sampleRate;
    private readonly string? _defaultLanguageTag;
    private OfflineRecognizer? _recognizer;
    private int _disposed;

    public SherpaOnnxTransducerSttEngine(
        string modelId,
        string encoderPath,
        string decoderPath,
        string joinerPath,
        string tokensPath,
        SherpaOnnxTransducerOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(encoderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(decoderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(joinerPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokensPath);

        if (!File.Exists(encoderPath))
        {
            throw new FileNotFoundException($"Transducer encoder ONNX file not found: '{encoderPath}'.", encoderPath);
        }

        if (!File.Exists(decoderPath))
        {
            throw new FileNotFoundException($"Transducer decoder ONNX file not found: '{decoderPath}'.", decoderPath);
        }

        if (!File.Exists(joinerPath))
        {
            throw new FileNotFoundException($"Transducer joiner ONNX file not found: '{joinerPath}'.", joinerPath);
        }

        if (!File.Exists(tokensPath))
        {
            throw new FileNotFoundException($"Transducer tokens.txt file not found: '{tokensPath}'.", tokensPath);
        }

        var opts = options ?? new SherpaOnnxTransducerOptions();
        var config = BuildConfig(encoderPath, decoderPath, joinerPath, tokensPath, opts);

        ModelId = modelId;
        _sampleRate = opts.SampleRate;
        _defaultLanguageTag = string.IsNullOrWhiteSpace(opts.DefaultLanguageTag)
            ? null
            : opts.DefaultLanguageTag.Trim();
        _recognizer = new OfflineRecognizer(config);
    }

    public string ModelId { get; }

    public static OfflineRecognizerConfig BuildConfig(
        string encoderPath,
        string decoderPath,
        string joinerPath,
        string tokensPath,
        SherpaOnnxTransducerOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encoderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(decoderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(joinerPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokensPath);

        var opts = options ?? new SherpaOnnxTransducerOptions();
        var config = new OfflineRecognizerConfig();

        config.FeatConfig.SampleRate = opts.SampleRate;
        config.FeatConfig.FeatureDim = opts.FeatureDim;

        config.ModelConfig.Tokens = tokensPath;
        config.ModelConfig.NumThreads = opts.NumThreads;
        config.ModelConfig.Provider = opts.Provider;
        config.ModelConfig.ModelType = opts.ModelType ?? string.Empty;
        config.ModelConfig.Transducer.Encoder = encoderPath;
        config.ModelConfig.Transducer.Decoder = decoderPath;
        config.ModelConfig.Transducer.Joiner = joinerPath;

        config.DecodingMethod = string.IsNullOrWhiteSpace(opts.DecodingMethod)
            ? "greedy_search"
            : opts.DecodingMethod;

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
