using GalaxyLiveSubtitle.Core.Abstractions;
using SherpaOnnx;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed record SherpaOnnxVadOptions(
    float Threshold = 0.50f,
    float MinSilenceDurationSeconds = 0.10f,
    float MinSpeechDurationSeconds = 0.10f,
    float MaxSpeechDurationSeconds = 4.5f,
    int WindowSize = 512,
    int SampleRate = 16_000,
    int NumThreads = 1,
    string Provider = "cpu",
    float BufferSizeInSeconds = 30f);

public sealed class SherpaOnnxVadEngine : IVadEngine
{
    private readonly Lock _lock = new();
    private readonly VadWindowAccumulator _accumulator;
    private VoiceActivityDetector? _detector;
    private bool _lastSpeechDetected;
    private int _disposed;

    public SherpaOnnxVadEngine(string modelId, string modelPath, SherpaOnnxVadOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException($"Silero VAD ONNX model file not found: '{modelPath}'.", modelPath);
        }

        var opts = options ?? new SherpaOnnxVadOptions();
        var config = BuildConfig(modelPath, opts);

        ModelId = modelId;
        _accumulator = new VadWindowAccumulator(Math.Max(1, opts.WindowSize));
        _detector = new VoiceActivityDetector(config, opts.BufferSizeInSeconds);
    }

    public string ModelId { get; }

    public static VadModelConfig BuildConfig(string modelPath, SherpaOnnxVadOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        var opts = options ?? new SherpaOnnxVadOptions();

        var config = new VadModelConfig
        {
            SampleRate = opts.SampleRate,
            NumThreads = opts.NumThreads,
            Provider = opts.Provider
        };

        config.SileroVad.Model = modelPath;
        config.SileroVad.Threshold = opts.Threshold;
        config.SileroVad.MinSilenceDuration = opts.MinSilenceDurationSeconds;
        config.SileroVad.MinSpeechDuration = opts.MinSpeechDurationSeconds;
        config.SileroVad.MaxSpeechDuration = opts.MaxSpeechDurationSeconds;
        config.SileroVad.WindowSize = opts.WindowSize;

        return config;
    }

    public bool IsSpeechDetected(ReadOnlySpan<float> samples16kMono)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (samples16kMono.IsEmpty)
        {
            return false;
        }

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_detector is null, this);

            var detector = _detector;
            var anySpeech = false;
            var emitted = _accumulator.Feed(samples16kMono, window =>
            {
                detector.AcceptWaveform(window);
                var isSpeech = detector.IsSpeechDetected();

                // Drain internal completed segment queue so native circular buffer never grows unbounded
                // during multi-hour viewing sessions while DynamicVadChunker owns utterance framing.
                var drainedSegment = false;
                while (!detector.IsEmpty())
                {
                    detector.Pop();
                    drainedSegment = true;
                }

                if (isSpeech || drainedSegment)
                {
                    anySpeech = true;
                }
            });

            if (emitted > 0)
            {
                _lastSpeechDetected = anySpeech;
            }

            return _lastSpeechDetected;
        }
    }

    public void Reset()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_lock)
        {
            if (_detector is null)
            {
                return;
            }

            _accumulator.Reset();
            _lastSpeechDetected = false;
            _detector.Reset();
            _detector.Clear();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_lock)
        {
            _detector?.Dispose();
            _detector = null;
        }
    }
}
