using System.Threading.Channels;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Ui;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class CommonSubtitlePhraseBankTests
{
    [Theory]
    [InlineData(DetectedLanguage.Ja, "ありがとうございます！", "감사합니다")]
    [InlineData(DetectedLanguage.Ja, "大丈夫ですか？", "괜찮으세요?")]
    [InlineData(DetectedLanguage.Ja, "ちょっと待って。", "잠깐만 기다려")]
    [InlineData(DetectedLanguage.En, "Thank you so much!", "정말 감사합니다")]
    [InlineData(DetectedLanguage.En, "Wait a second...", "잠깐만요")]
    [InlineData(DetectedLanguage.Zh, "非常感谢！", "정말 감사합니다")]
    [InlineData(DetectedLanguage.Zh, "没关系。", "괜찮아요")]
    public void TryTranslate_HitsCuratedMultilingualPhrases_IgnoringTrailingPunctuationAndCase(
        DetectedLanguage language,
        string sourceText,
        string expectedKorean)
    {
        Assert.True(CommonSubtitlePhraseBank.Count >= 100);
        var hit = CommonSubtitlePhraseBank.TryTranslate(language, sourceText, out var translated);

        Assert.True(hit);
        Assert.Equal(expectedKorean, translated);
    }

    [Fact]
    public void TryTranslate_DoesNotMatchArbitraryLongSentences()
    {
        Assert.False(CommonSubtitlePhraseBank.TryTranslate(
            DetectedLanguage.Ja,
            "今日は本当に天気がいいですね、公園に行きましょうか。",
            out _));
        Assert.False(CommonSubtitlePhraseBank.TryTranslate(
            DetectedLanguage.En,
            "Wait!",
            out _));
    }

    [Fact]
    public async Task Orchestrator_CommonPhraseHit_SkipsLlmAndEmitsInstantTranslatedSubtitle()
    {
        var sink = new CapturingSink();
        using var vad = new SimpleVad();
        using var stt = new StubStt("<|ja|><|Speech|>ありがとうございます！");
        using var mt = new CountingMt();

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateTone(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilence(6_400, 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.Equal(0, mt.CallCount);
        var state = Assert.Single(sink.Events);
        Assert.Equal(SubtitleStage.Translated, state.Stage);
        Assert.Equal(DetectedLanguage.Ja, state.SourceLanguage);
        Assert.Equal("ありがとうございます！", state.PreviewSourceText);
        Assert.Equal("감사합니다", state.PrimaryKoreanText);
        Assert.False(state.IsTranslating);
    }

    [Fact]
    public async Task Orchestrator_WhenCustomGlossaryIsConfigured_BypassesCommonPhraseBank()
    {
        var sink = new CapturingSink();
        using var vad = new SimpleVad();
        using var stt = new StubStt("<|ja|><|Speech|>ありがとうございます");
        using var mt = new CountingMt("고맙습니다(용어집)");

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt);

        orchestrator.UpdateRuntimeSettings(
            SubtitleDisplayMode.Bilingual,
            new SubtitleRuntimePreferences(GlossaryText: "ありがとう=고맙습니다"));

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateTone(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilence(6_400, 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.Equal(1, mt.CallCount);
        Assert.Equal("고맙습니다(용어집)", sink.Events[^1].PrimaryKoreanText);
    }

    private static AudioFramePacket CreateTone(int samples, long timestampMs)
    {
        var buf = new float[samples];
        Array.Fill(buf, 0.4f);
        return AudioFramePacket.CreatePooled(buf, timestampMs, isDiscontinuity: false);
    }

    private static AudioFramePacket CreateSilence(int samples, long timestampMs)
        => AudioFramePacket.CreatePooled(new float[samples], timestampMs, isDiscontinuity: false);

    private sealed class CapturingSink : ISubtitleDisplaySink
    {
        private readonly Lock _lock = new();
        private readonly List<SubtitleState> _events = [];
        public IReadOnlyList<SubtitleState> Events { get { lock (_lock) { return [.. _events]; } } }
        public void OnSubtitleChanged(SubtitleState state) { lock (_lock) { _events.Add(state); } }
    }

    private sealed class SimpleVad : IVadEngine
    {
        public string ModelId => "vad";
        public bool IsSpeechDetected(ReadOnlySpan<float> samples16kMono)
        {
            foreach (var s in samples16kMono)
            {
                if (MathF.Abs(s) > 0.1f) return true;
            }
            return false;
        }
        public void Reset() { }
        public void Dispose() { }
    }

    private sealed class StubStt(string rawText) : ISttEngine
    {
        public string ModelId => "stt";
        public Task<SttTranscriptionResult> TranscribeAsync(ReadOnlyMemory<float> samples16kMono, CancellationToken ct = default)
            => Task.FromResult(new SttTranscriptionResult(rawText, null));
        public void Dispose() { }
    }

    private sealed class CountingMt(string response = "LLM번역") : ITranslationEngine
    {
        private int _calls;
        public string ModelId => "mt";
        public int CallCount => Volatile.Read(ref _calls);
        public Task<string> TranslateAsync(string prompt, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(response);
        }
        public void Dispose() { }
    }
}
