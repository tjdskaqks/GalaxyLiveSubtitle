using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Tests.TestSupport;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Benchmarks;

public sealed class PipelinePerformanceBenchmarkTests
{
    [Fact]
    public async Task TranslationLruCacheHit_AchievesOver100xSpeedupComparedToSimulatedMtLatency()
    {
        const int simulatedMtLatencyMs = 100;
        var sink = new List<SubtitleState>();
        using var vad = new BenchAmplitudeVad();
        using var stt = new BenchSttEngine("<|en|><|Speech|>Wait!");
        using var mt = new DelayedTranslationEngine(TimeSpan.FromMilliseconds(simulatedMtLatencyMs), "잠깐만요!");

        using var orchestrator = new SubtitleOrchestrator(
            new CallbackSink(sink.Add),
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt);

        // Warm-up / first utterance (cache miss -> incurs simulated 100ms MT latency)
        var swMiss = Stopwatch.StartNew();
        await FeedSingleUtteranceAsync(orchestrator, startTsMs: 0);
        swMiss.Stop();

        Assert.Equal(1, mt.CallCount);
        Assert.Equal(1, orchestrator.TranslationCache.Count);

        // Measure 100 repeated normalized utterances ("Wait!") hitting TranslationLruCache
        const int cacheHitRuns = 100;
        var swHits = Stopwatch.StartNew();
        for (var i = 0; i < cacheHitRuns; i++)
        {
            await FeedSingleUtteranceAsync(orchestrator, startTsMs: (i + 1) * 1_000L);
        }
        swHits.Stop();

        var avgCacheHitMs = swHits.Elapsed.TotalMilliseconds / cacheHitRuns;
        var speedup = swMiss.Elapsed.TotalMilliseconds / Math.Max(avgCacheHitMs, 0.0001);

        Assert.Equal(1, mt.CallCount); // MT engine NEVER invoked again
        Assert.Equal(cacheHitRuns, orchestrator.TranslationCache.Hits);
        Assert.True(
            speedup >= 100.0,
            $"Expected >= 100x LRU cache speedup over {simulatedMtLatencyMs}ms MT latency, actual {speedup:F1}x (miss={swMiss.Elapsed.TotalMilliseconds:F2}ms, hit={avgCacheHitMs:F4}ms).");
    }

    [Fact]
    public async Task StreamingTranslation_ReducesTimeToFirstKoreanTokenByAtLeast4xComparedToFullSentenceWait()
    {
        var time = new FakeTimeProvider();
        var events = new List<(SubtitleStage Stage, TimeSpan Elapsed, string? Text)>();
        var startTimestamp = time.GetTimestamp();

        using var vad = new BenchAmplitudeVad();
        using var stt = new BenchSttEngine("<|en|><|Speech|>This is a long real-time subtitle sentence.");
        using var streamingMt = new PacedFakeStreamingEngine(
            time,
            tokens: ["이것은 ", "실시간 ", "스트리밍 ", "한국어 ", "자막 ", "문장입니다."],
            perTokenDelay: TimeSpan.FromMilliseconds(40));

        using var orchestrator = new SubtitleOrchestrator(
            new CallbackSink(s => events.Add((s.Stage, time.GetElapsedTime(startTimestamp), s.PrimaryKoreanText))),
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => streamingMt,
            timeProvider: time);

        await FeedSingleUtteranceAsync(orchestrator, startTsMs: 0);

        var firstStreaming = events.First(e => e.Stage == SubtitleStage.StreamingTranslation);
        var finalTranslated = events.First(e => e.Stage == SubtitleStage.Translated);

        var ttftMs = firstStreaming.Elapsed.TotalMilliseconds;
        var totalMs = finalTranslated.Elapsed.TotalMilliseconds;
        var ttftSpeedup = totalMs / Math.Max(ttftMs, 1.0);

        Assert.True(ttftMs > 0);
        Assert.True(totalMs >= 240.0);
        Assert.True(
            ttftSpeedup >= 4.0,
            $"Expected >= 4x TTFT speedup via token streaming, actual {ttftSpeedup:F2}x (TTFT={ttftMs:F1}ms, Full={totalMs:F1}ms).");
    }

    [Fact]
    public void SimdAudioResamplerAndTensorPrimitivesRms_ProduceAccurateOutputAtHighThroughput()
    {
        const int framesPerChunk = 960; // 20 ms @ 48 kHz stereo
        const int chunkCount = 500;     // 10 seconds of 48 kHz stereo PCM16
        var stereoBytes = TestAudioSignals.CreateStereoPcm16SineBytes(framesPerChunk, sampleRateHz: 48_000, frequencyHz: 1_000.0, peak: 26_214);
        var outputBuffer = new float[320];

        var resampler = new AudioResampler(16_000);
        var detector = new SeekDiscontinuityDetector();

        // Warm-up
        resampler.DownsamplePcm16To16kMono(stereoBytes, 48_000, 2, outputBuffer);
        resampler.Reset();
        detector.Reset();

        var sw = Stopwatch.StartNew();
        float lastRms = 0f;
        for (var i = 0; i < chunkCount; i++)
        {
            var written = resampler.DownsamplePcm16To16kMono(stereoBytes, 48_000, 2, outputBuffer);
            Assert.Equal(320, written);
            lastRms = SeekDiscontinuityDetector.ComputeRms(outputBuffer.AsSpan(0, written));
            Assert.False(detector.EvaluateFrame(outputBuffer.AsSpan(0, written), i * 20L));
        }
        sw.Stop();

        // Expected RMS of 0.8 amplitude sine wave ≈ 0.8 / sqrt(2) ≈ 0.5657 (with 3-tap FIR gain ~0.9957)
        Assert.InRange(lastRms, 0.50f, 0.62f);

        // 10 seconds of audio must process in well under 250ms even in Debug mode (40x+ real-time)
        Assert.True(
            sw.Elapsed.TotalMilliseconds < 250.0,
            $"Expected 10s of 48kHz stereo audio to process in < 250ms, actual {sw.Elapsed.TotalMilliseconds:F2}ms.");
    }

    private static async Task FeedSingleUtteranceAsync(SubtitleOrchestrator orchestrator, long startTsMs)
    {
        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        var speech = new float[6_400];
        Array.Fill(speech, 0.5f);
        var silence = new float[6_400];

        await channel.Writer.WriteAsync(AudioFramePacket.CreatePooled(speech, startTsMs, isDiscontinuity: false));
        await channel.Writer.WriteAsync(AudioFramePacket.CreatePooled(silence, startTsMs + 400, isDiscontinuity: false));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);
    }

    private sealed class CallbackSink(Action<SubtitleState> onChanged) : ISubtitleDisplaySink
    {
        public void OnSubtitleChanged(SubtitleState state) => onChanged(state);
    }

    private sealed class BenchAmplitudeVad : IVadEngine
    {
        public string ModelId => "bench-vad";
        public bool IsSpeechDetected(ReadOnlySpan<float> samples16kMono) => !samples16kMono.IsEmpty && MathF.Abs(samples16kMono[0]) > 0.1f;
        public void Reset() { }
        public void Dispose() { }
    }

    private sealed class BenchSttEngine(string rawText) : ISttEngine
    {
        public string ModelId => "bench-stt";
        public Task<SttTranscriptionResult> TranscribeAsync(ReadOnlyMemory<float> samples16kMono, CancellationToken ct = default)
            => Task.FromResult(new SttTranscriptionResult(rawText, null));
        public void Dispose() { }
    }

    private sealed class DelayedTranslationEngine(TimeSpan latency, string result) : ITranslationEngine
    {
        private int _callCount;
        public int CallCount => Volatile.Read(ref _callCount);
        public string ModelId => "bench-delayed-mt";

        public async Task<string> TranslateAsync(string prompt, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _callCount);
            await Task.Delay(latency, ct);
            return result;
        }

        public void Dispose() { }
    }

    private sealed class PacedFakeStreamingEngine(
        FakeTimeProvider timeProvider,
        IReadOnlyList<string> tokens,
        TimeSpan perTokenDelay) : IStreamingTranslationEngine
    {
        public string ModelId => "bench-streaming-mt";

        public Task<string> TranslateAsync(string prompt, CancellationToken ct = default)
            => Task.FromResult(string.Concat(tokens));

        public async IAsyncEnumerable<string> TranslateStreamingAsync(
            string systemPrefix,
            string userTurnPrompt,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            foreach (var token in tokens)
            {
                ct.ThrowIfCancellationRequested();
                timeProvider.Advance(perTokenDelay);
                await Task.Yield();
                yield return token;
            }
        }

        public void Dispose() { }
    }
}
