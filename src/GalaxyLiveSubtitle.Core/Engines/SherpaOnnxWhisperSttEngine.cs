using GalaxyLiveSubtitle.Core.Abstractions;
using SherpaOnnx;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed record SherpaOnnxWhisperOptions(
    int SampleRate = 16_000,
    int FeatureDim = 80,
    string Language = "",
    string Task = "transcribe",
    int TailPaddings = 120,
    int NumThreads = 4,
    string Provider = "cpu");

/// <summary>
/// On-device Whisper (Large-v3-Turbo INT8 / Small INT8) STT adapter via Sherpa-ONNX.
/// Provides superior Korean accuracy and background-music (BGM) resistance for short-form videos/Reels,
/// and supports per-utterance runtime language hints via <c>OfflineStream.SetOption("language", ...)</c>.
/// </summary>
public sealed class SherpaOnnxWhisperSttEngine : ISttEngine
{
    private readonly Lock _lock = new();
    private readonly int _sampleRate;
    private OfflineRecognizer? _recognizer;
    private int _disposed;

    public SherpaOnnxWhisperSttEngine(
        string modelId,
        string encoderPath,
        string decoderPath,
        string tokensPath,
        SherpaOnnxWhisperOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(encoderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(decoderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokensPath);

        if (!File.Exists(encoderPath))
        {
            throw new FileNotFoundException($"Whisper encoder ONNX file not found: '{encoderPath}'.", encoderPath);
        }

        if (!File.Exists(decoderPath))
        {
            throw new FileNotFoundException($"Whisper decoder ONNX file not found: '{decoderPath}'.", decoderPath);
        }

        if (!File.Exists(tokensPath))
        {
            throw new FileNotFoundException($"Whisper tokens.txt file not found: '{tokensPath}'.", tokensPath);
        }

        var opts = options ?? new SherpaOnnxWhisperOptions();
        var config = BuildConfig(encoderPath, decoderPath, tokensPath, opts);

        ModelId = modelId;
        _sampleRate = opts.SampleRate;
        _recognizer = new OfflineRecognizer(config);
    }

    public string ModelId { get; }

    public static OfflineRecognizerConfig BuildConfig(
        string encoderPath,
        string decoderPath,
        string tokensPath,
        SherpaOnnxWhisperOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encoderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(decoderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokensPath);

        var opts = options ?? new SherpaOnnxWhisperOptions();
        var config = new OfflineRecognizerConfig();

        config.FeatConfig.SampleRate = opts.SampleRate;
        config.FeatConfig.FeatureDim = opts.FeatureDim;

        config.ModelConfig.Tokens = tokensPath;
        config.ModelConfig.NumThreads = opts.NumThreads;
        config.ModelConfig.Provider = opts.Provider;
        config.ModelConfig.Whisper.Encoder = encoderPath;
        config.ModelConfig.Whisper.Decoder = decoderPath;
        config.ModelConfig.Whisper.Language = opts.Language;
        config.ModelConfig.Whisper.Task = opts.Task;
        config.ModelConfig.Whisper.TailPaddings = opts.TailPaddings;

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
            return Task.FromResult(new SttTranscriptionResult(string.Empty, null));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_recognizer is null, this);

                using var stream = _recognizer.CreateStream();
                if (!string.IsNullOrWhiteSpace(languageHint))
                {
                    stream.SetOption("language", languageHint.Trim().ToLowerInvariant());
                }

                stream.AcceptWaveform(_sampleRate, SherpaOnnxAudioBufferHelper.AsExactArray(samples16kMono));
                _recognizer.Decode(stream);

                var rawText = stream.Result?.Text?.Trim() ?? string.Empty;
                return new SttTranscriptionResult(rawText, string.IsNullOrWhiteSpace(languageHint) ? null : languageHint);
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
