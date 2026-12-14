using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Inference;
using SherpaOnnx;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed record SherpaOnnxSenseVoiceOptions(
    int SampleRate = 16_000,
    int FeatureDim = 80,
    string Language = "auto",
    bool UseInverseTextNormalization = true,
    int NumThreads = 4,
    string Provider = "cpu");

public sealed class SherpaOnnxSenseVoiceSttEngine : ISttEngine
{
    private readonly Lock _lock = new();
    private readonly int _sampleRate;
    private OfflineRecognizer? _recognizer;
    private int _disposed;

    public SherpaOnnxSenseVoiceSttEngine(
        string modelId,
        string modelPath,
        string tokensPath,
        SherpaOnnxSenseVoiceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokensPath);

        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException($"SenseVoice ONNX model file not found: '{modelPath}'.", modelPath);
        }

        if (!File.Exists(tokensPath))
        {
            throw new FileNotFoundException($"SenseVoice tokens.txt file not found: '{tokensPath}'.", tokensPath);
        }

        var opts = options ?? new SherpaOnnxSenseVoiceOptions();
        var config = BuildConfig(modelPath, tokensPath, opts);

        ModelId = modelId;
        _sampleRate = opts.SampleRate;
        _recognizer = new OfflineRecognizer(config);
    }

    public string ModelId { get; }

    public static OfflineRecognizerConfig BuildConfig(
        string modelPath,
        string tokensPath,
        SherpaOnnxSenseVoiceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokensPath);

        var opts = options ?? new SherpaOnnxSenseVoiceOptions();
        var config = new OfflineRecognizerConfig();

        config.FeatConfig.SampleRate = opts.SampleRate;
        config.FeatConfig.FeatureDim = opts.FeatureDim;

        config.ModelConfig.Tokens = tokensPath;
        config.ModelConfig.NumThreads = opts.NumThreads;
        config.ModelConfig.Provider = opts.Provider;
        config.ModelConfig.SenseVoice.Model = modelPath;
        config.ModelConfig.SenseVoice.Language = opts.Language;
        config.ModelConfig.SenseVoice.UseInverseTextNormalization = opts.UseInverseTextNormalization ? 1 : 0;

        return config;
    }

    public Task<SttTranscriptionResult> TranscribeAsync(
        ReadOnlyMemory<float> samples16kMono,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ct.ThrowIfCancellationRequested();

        if (samples16kMono.IsEmpty)
        {
            return Task.FromResult(new SttTranscriptionResult(string.Empty, null));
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

                var result = stream.Result;
                var rawText = result?.Text ?? string.Empty;
                var detectedLangTag = SenseVoiceOutputParser.TryExtractLanguageTagFromTokens(result?.Tokens);
                return new SttTranscriptionResult(rawText, detectedLangTag);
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
