using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Inference;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class DynamicVadChunkerTests
{
    private const int SampleRateHz = 16_000;

    private static float[] CreateSamples(int count, float value = 0.25f)
    {
        var buffer = new float[count];
        Array.Fill(buffer, value);
        return buffer;
    }

    [Fact]
    public void ProcessFrame_ContinuousSpeechReaching4500Ms_ForceSplitsImmediatelyAt72000Samples()
    {
        var options = new VadChunkingOptions(
            SampleRateHz: SampleRateHz,
            SilenceFlushMs: 350,
            MaxUtteranceMs: 4_500,
            MinUtteranceMs: 180);

        using var chunker = new DynamicVadChunker(options);
        using var vad = new ScriptedVadEngine(speechFrames: true);

        // Feed 100 ms frames (1,600 samples each) for 4.5 seconds = 45 frames = 72,000 samples
        var frame100Ms = CreateSamples(1_600, 0.5f);
        var emitted = new List<float[]>();

        for (var i = 0; i < 44; i++)
        {
            emitted.AddRange(chunker.ProcessFrame(frame100Ms, vad));
        }

        Assert.Empty(emitted);
        Assert.Equal(70_400, chunker.BufferedSampleCount);

        // 45th frame hits 72,000 samples -> immediate forced flush!
        emitted.AddRange(chunker.ProcessFrame(frame100Ms, vad));

        var chunk = Assert.Single(emitted);
        Assert.Equal(72_000, chunk.Length);
        Assert.Equal(0, chunker.BufferedSampleCount);
    }

    [Fact]
    public void ProcessFrame_SpeechFollowedBy350MsSilence_FlushesExactlyAtThreshold()
    {
        using var chunker = new DynamicVadChunker();
        using var vad = new ScriptedVadEngine(speechFrames: true);

        // 500 ms speech (8,000 samples)
        var speech500Ms = CreateSamples(8_000, 0.4f);
        Assert.Empty(chunker.ProcessFrame(speech500Ms, vad));

        // 340 ms silence (5,440 samples) -> must NOT flush yet (threshold is 350 ms = 5,600 samples)
        vad.NextIsSpeech = false;
        var silence340Ms = CreateSamples(5_440, 0f);
        Assert.Empty(chunker.ProcessFrame(silence340Ms, vad));

        // +10 ms silence (160 samples -> total 5,600 samples = 350 ms) -> flush!
        var silence10Ms = CreateSamples(160, 0f);
        var chunks = chunker.ProcessFrame(silence10Ms, vad);

        var chunk = Assert.Single(chunks);
        Assert.Equal(8_000, chunk.Length);
        Assert.Equal(0, chunker.BufferedSampleCount);
        Assert.False(chunker.IsInSpeech);
    }

    [Fact]
    public void ProcessFrame_NoiseClickBelow180Ms_IsDiscardedOnSilenceFlush()
    {
        using var chunker = new DynamicVadChunker();
        using var vad = new ScriptedVadEngine(speechFrames: true);

        // 150 ms click (2,400 samples < 2,880 MinUtteranceSamples)
        var click150Ms = CreateSamples(2_400, 0.8f);
        Assert.Empty(chunker.ProcessFrame(click150Ms, vad));

        // Followed by 350 ms silence (5,600 samples)
        vad.NextIsSpeech = false;
        var silence350Ms = CreateSamples(5_600, 0f);
        var chunks = chunker.ProcessFrame(silence350Ms, vad);

        Assert.Empty(chunks);
        Assert.Equal(0, chunker.BufferedSampleCount);
        Assert.False(chunker.IsInSpeech);
    }

    [Fact]
    public void ProcessFrame_BriefPauseUnder350Ms_MergesSurroundingSpeechIntoSingleUtterance()
    {
        using var chunker = new DynamicVadChunker();
        using var vad = new ScriptedVadEngine(speechFrames: true);

        // 300 ms speech (4,800) + 100 ms brief pause (1,600) + 300 ms speech (4,800) + 350 ms silence (5,600)
        Assert.Empty(chunker.ProcessFrame(CreateSamples(4_800, 0.3f), vad));

        vad.NextIsSpeech = false;
        Assert.Empty(chunker.ProcessFrame(CreateSamples(1_600, 0f), vad));

        vad.NextIsSpeech = true;
        Assert.Empty(chunker.ProcessFrame(CreateSamples(4_800, 0.3f), vad));

        vad.NextIsSpeech = false;
        var chunks = chunker.ProcessFrame(CreateSamples(5_600, 0f), vad);

        var chunk = Assert.Single(chunks);
        // Preserves brief inter-word pause (4800 + 1600 + 4800 = 11,200), excludes trailing 350ms silence
        Assert.Equal(11_200, chunk.Length);
    }

    [Fact]
    public void Reset_ClearsBufferedSamplesSilenceState_AndResetsVadEngine()
    {
        using var chunker = new DynamicVadChunker();
        using var vad = new ScriptedVadEngine(speechFrames: true);

        chunker.ProcessFrame(CreateSamples(6_400, 0.5f), vad);
        Assert.Equal(6_400, chunker.BufferedSampleCount);
        Assert.True(chunker.IsInSpeech);

        chunker.Reset(vad);

        Assert.Equal(0, chunker.BufferedSampleCount);
        Assert.False(chunker.IsInSpeech);
        Assert.Equal(1, vad.ResetCount);

        // Subsequent silence does NOT flush pre-reset audio
        vad.NextIsSpeech = false;
        Assert.Empty(chunker.ProcessFrame(CreateSamples(6_000, 0f), vad));
    }

    [Theory]
    [InlineData(0, 350, 4500, 180)]
    [InlineData(16000, 0, 4500, 180)]
    [InlineData(16000, 350, 0, 180)]
    [InlineData(16000, 350, 500, 600)]
    public void Constructor_InvalidOptions_ThrowsArgumentOutOfRangeException(
        int sampleRate,
        int silenceFlushMs,
        int maxUtteranceMs,
        int minUtteranceMs)
    {
        var options = new VadChunkingOptions(sampleRate, silenceFlushMs, maxUtteranceMs, minUtteranceMs);
        Assert.Throws<ArgumentOutOfRangeException>(() => new DynamicVadChunker(options));
    }

    private sealed class ScriptedVadEngine(bool speechFrames) : IVadEngine
    {
        public bool NextIsSpeech { get; set; } = speechFrames;
        public int ResetCount { get; private set; }
        public string ModelId => "scripted-vad";

        public bool IsSpeechDetected(ReadOnlySpan<float> samples16kMono) => NextIsSpeech;

        public void Reset() => ResetCount++;

        public void Dispose() { }
    }
}
