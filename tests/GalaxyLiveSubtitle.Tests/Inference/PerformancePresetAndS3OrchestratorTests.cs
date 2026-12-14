using System.Collections.Concurrent;
using System.Threading.Channels;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Transcript;
using GalaxyLiveSubtitle.Core.Ui;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class PerformancePresetAndS3OrchestratorTests
{
    [Theory]
    [InlineData(PerformancePreset.UltraFast, 200, 2_800, 0, 64)]
    [InlineData(PerformancePreset.Balanced, 280, 3_600, 1, 96)]
    [InlineData(PerformancePreset.HighQuality, 450, 5_000, 2, 144)]
    public void PerformancePresetProfile_Resolve_MatchesExactSpec(
        PerformancePreset preset,
        int expectedSilenceMs,
        int expectedMaxUtteranceMs,
        int expectedContextSentences,
        int expectedMaxTokens)
    {
        var profile = PerformancePresetProfile.Resolve(preset);

        Assert.Equal(preset, profile.Preset);
        Assert.Equal(expectedSilenceMs, profile.SilenceFlushMs);
        Assert.Equal(expectedMaxUtteranceMs, profile.MaxUtteranceMs);
        Assert.Equal(expectedContextSentences, profile.MaxContextSentences);
        Assert.Equal(expectedMaxTokens, profile.MaxTokens);
    }

    [Fact]
    public void PerformancePresetProfile_InvalidEnum_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PerformancePresetProfile.Resolve((PerformancePreset)99));
    }

    [Theory]
    [InlineData(SpokenLanguageHint.En, "<|ko|><|Speech|>Hello world", DetectedLanguage.En, true)]
    [InlineData(SpokenLanguageHint.Ja, "<|zh|><|Speech|>ありがとう", DetectedLanguage.Ja, true)]
    [InlineData(SpokenLanguageHint.Zh, "<|en|><|Speech|>你好", DetectedLanguage.Zh, true)]
    [InlineData(SpokenLanguageHint.Ko, "<|en|><|Speech|>안녕하세요", DetectedLanguage.Ko, false)]
    [InlineData(SpokenLanguageHint.Auto, "<|en|><|Speech|>Hello world", DetectedLanguage.En, true)]
    public void SenseVoiceOutputParser_WithLanguageHint_OverridesDetectedLanguageWhenNotAuto(
        SpokenLanguageHint hint,
        string rawText,
        DetectedLanguage expectedLanguage,
        bool expectedRequiresTranslation)
    {
        var parsed = SenseVoiceOutputParser.Parse(new SttTranscriptionResult(rawText, null), hint);

        Assert.Equal(expectedLanguage, parsed.Language);
        Assert.Equal(expectedRequiresTranslation, parsed.RequiresTranslation);
    }

    [Fact]
    public async Task Orchestrator_OriginalOnlyMode_MakesZeroTranslationCalls_AndRecordsTranscript()
    {
        var sink = new CapturingSink();
        var history = new SubtitleHistoryStore();
        var time = new FakeTimeProvider();
        using var vad = new SimpleAmplitudeVad();
        using var stt = new DelegateStt((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|en|><|Speech|>Practice shadowing every day.", null)));
        using var mt = new CountingTranslation((_, _) => Task.FromResult("SHOULD NOT BE CALLED"));

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt,
            timeProvider: time,
            historyStore: history);

        orchestrator.UpdateRuntimeSettings(
            SubtitleDisplayMode.OriginalOnly,
            new SubtitleRuntimePreferences());

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        time.Advance(TimeSpan.FromSeconds(2));
        await channel.Writer.WriteAsync(CreateTonePacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.Equal(0, mt.CallCount);
        var state = Assert.Single(sink.Events);
        Assert.Equal(SubtitleStage.FinalKorean, state.Stage);
        Assert.Equal(DetectedLanguage.En, state.SourceLanguage);
        Assert.Null(state.PreviewSourceText);
        Assert.Equal("Practice shadowing every day.", state.PrimaryKoreanText);

        var entry = Assert.Single(history.GetSnapshot());
        Assert.Equal(TimeSpan.FromSeconds(2), entry.StartOffset);
        Assert.Equal(TimeSpan.FromSeconds(5.5), entry.EndOffset);
        Assert.Equal("Practice shadowing every day.", entry.SourceText);
        Assert.Null(entry.TranslatedKoreanText);
    }

    [Fact]
    public async Task Orchestrator_RecordsHistoryWithRelativeOffsetsAndClampsOverlap()
    {
        var sink = new CapturingSink();
        var history = new SubtitleHistoryStore();
        var time = new FakeTimeProvider();
        using var vad = new SimpleAmplitudeVad();

        var sttIndex = 0;
        using var stt = new DelegateStt((_, _) =>
        {
            var idx = Interlocked.Increment(ref sttIndex);
            return Task.FromResult(idx == 1
                ? new SttTranscriptionResult("<|en|><|Speech|>First line", null)
                : new SttTranscriptionResult("<|ko|><|Speech|>두 번째 한국어", null));
        });
        using var mt = new CountingTranslation((_, _) => Task.FromResult("첫 번째 줄"));

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt,
            timeProvider: time,
            historyStore: history);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        var runTask = orchestrator.RunAsync(channel.Reader);

        time.Advance(TimeSpan.FromSeconds(1));
        await channel.Writer.WriteAsync(CreateTonePacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        await WaitUntilAsync(() => history.Count == 1);

        time.Advance(TimeSpan.FromSeconds(1.5)); // t = 2.5s (< 1 + 3.5s)
        await channel.Writer.WriteAsync(CreateTonePacket(6_400, 1_500));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 1_900));
        channel.Writer.Complete();
        await runTask;

        var entries = history.GetSnapshot();
        Assert.Equal(2, entries.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), entries[0].StartOffset);
        Assert.Equal(TimeSpan.FromSeconds(2.5), entries[0].EndOffset);
        Assert.Equal("First line", entries[0].SourceText);
        Assert.Equal("첫 번째 줄", entries[0].TranslatedKoreanText);

        Assert.Equal(TimeSpan.FromSeconds(2.5), entries[1].StartOffset);
        Assert.Equal(TimeSpan.FromSeconds(6.0), entries[1].EndOffset);
        Assert.Null(entries[1].SourceText);
        Assert.Equal("두 번째 한국어", entries[1].TranslatedKoreanText);
    }

    [Fact]
    public async Task Orchestrator_SoundEventOnly_SkipsLlmAndEmitsSoundLabel()
    {
        var sink = new CapturingSink();
        using var vad = new SimpleAmplitudeVad();
        using var stt = new DelegateStt((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|en|><|Music|>", null)));
        using var mt = new CountingTranslation((_, _) => Task.FromResult("SHOULD NOT BE CALLED"));

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateTonePacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.Equal(0, mt.CallCount);
        var state = Assert.Single(sink.Events);
        Assert.Equal(SubtitleStage.FinalKorean, state.Stage);
        Assert.Equal("[음악]", state.PrimaryKoreanText);
    }

    [Fact]
    public async Task Orchestrator_HallucinationText_IsSuppressedCompletely()
    {
        var sink = new CapturingSink();
        var history = new SubtitleHistoryStore();
        using var vad = new SimpleAmplitudeVad();
        using var stt = new DelegateStt((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|en|><|Speech|>Thank you for watching.", null)));
        using var mt = new CountingTranslation((_, _) => Task.FromResult("SHOULD NOT BE CALLED"));

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt,
            historyStore: history);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateTonePacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.Equal(0, mt.CallCount);
        Assert.Empty(sink.Events);
        Assert.Equal(0, history.Count);
    }

    [Fact]
    public async Task Orchestrator_Glossary_InjectsPromptHintAndReplacesPostTranslation()
    {
        var sink = new CapturingSink();
        string? capturedPrompt = null;
        using var vad = new SimpleAmplitudeVad();
        using var stt = new DelegateStt((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|en|><|Speech|>Deploy the Kubernetes cluster.", null)));
        using var mt = new CountingTranslation((prompt, _) =>
        {
            capturedPrompt = prompt;
            return Task.FromResult("Kubernetes 클러스터를 배포하세요.");
        });

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt);

        orchestrator.UpdateRuntimeSettings(
            SubtitleDisplayMode.Bilingual,
            new SubtitleRuntimePreferences(GlossaryText: "Kubernetes=쿠버네티스"));

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateTonePacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.NotNull(capturedPrompt);
        Assert.Contains("Kubernetes => 쿠버네티스", capturedPrompt);
        var final = sink.Events.Last();
        Assert.Equal("쿠버네티스 클러스터를 배포하세요.", final.PrimaryKoreanText);
    }

    [Fact]
    public async Task Orchestrator_UltraFastPreset_UsesZeroContextSentences()
    {
        var sink = new CapturingSink();
        var prompts = new ConcurrentQueue<string>();
        var sttCount = 0;

        using var vad = new SimpleAmplitudeVad();
        using var stt = new DelegateStt((_, _) =>
        {
            var n = Interlocked.Increment(ref sttCount);
            return Task.FromResult(n == 1
                ? new SttTranscriptionResult("<|en|><|Speech|>Line one unique", null)
                : new SttTranscriptionResult("<|en|><|Speech|>Line two unique", null));
        });
        using var mt = new CountingTranslation((prompt, _) =>
        {
            prompts.Enqueue(prompt);
            return Task.FromResult("번역 문장");
        });

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt);

        orchestrator.UpdateRuntimeSettings(
            SubtitleDisplayMode.Bilingual,
            new SubtitleRuntimePreferences(Preset: PerformancePreset.UltraFast));

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateTonePacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        await channel.Writer.WriteAsync(CreateTonePacket(6_400, 1_000));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 1_400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        var captured = prompts.ToArray();
        Assert.Equal(2, captured.Length);
        Assert.DoesNotContain("Recent subtitle context:", captured[1]);
        Assert.DoesNotContain("Line one unique", captured[1]);
    }

    [Fact]
    public async Task Orchestrator_DrmSilenceMonitor_TriggersOnContinuousInternalMediaSilence()
    {
        var sink = new CapturingSink();
        var drmMonitor = new DrmSilenceMonitor();
        using var vad = new SimpleAmplitudeVad();

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            drmSilenceMonitor: drmMonitor);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        for (var i = 0; i < 8; i++)
        {
            await channel.Writer.WriteAsync(CreateSilencePacket(16_000, i * 1_000));
        }

        channel.Writer.Complete();
        await orchestrator.RunAsync(channel.Reader);

        Assert.True(drmMonitor.IsDrmSuspected);
    }

    private static AudioFramePacket CreateTonePacket(int sampleCount, long timestampMs)
    {
        var data = new float[sampleCount];
        Array.Fill(data, 0.4f);
        return AudioFramePacket.CreatePooled(data, timestampMs, isDiscontinuity: false);
    }

    private static AudioFramePacket CreateSilencePacket(int sampleCount, long timestampMs)
        => AudioFramePacket.CreatePooled(new float[sampleCount], timestampMs, isDiscontinuity: false);

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!predicate())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition was not satisfied within timeout.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class CapturingSink : ISubtitleDisplaySink
    {
        private readonly Lock _lock = new();
        private readonly List<SubtitleState> _events = [];

        public IReadOnlyList<SubtitleState> Events
        {
            get { lock (_lock) { return [.. _events]; } }
        }

        public void OnSubtitleChanged(SubtitleState state)
        {
            lock (_lock)
            {
                _events.Add(state);
            }
        }
    }

    private sealed class SimpleAmplitudeVad : IVadEngine
    {
        public string ModelId => "test-vad";

        public bool IsSpeechDetected(ReadOnlySpan<float> samples16kMono)
        {
            foreach (var sample in samples16kMono)
            {
                if (MathF.Abs(sample) > 0.1f)
                {
                    return true;
                }
            }

            return false;
        }

        public void Reset() { }
        public void Dispose() { }
    }

    private sealed class DelegateStt(Func<ReadOnlyMemory<float>, CancellationToken, Task<SttTranscriptionResult>> fn) : ISttEngine
    {
        public string ModelId => "test-stt";
        public Task<SttTranscriptionResult> TranscribeAsync(ReadOnlyMemory<float> samples16kMono, CancellationToken ct = default)
            => fn(samples16kMono, ct);
        public void Dispose() { }
    }

    private sealed class CountingTranslation(Func<string, CancellationToken, Task<string>> fn) : ITranslationEngine
    {
        private int _calls;
        public string ModelId => "test-mt";
        public int CallCount => Volatile.Read(ref _calls);

        public Task<string> TranslateAsync(string prompt, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _calls);
            return fn(prompt, ct);
        }

        public void Dispose() { }
    }
}
