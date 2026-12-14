using System.Buffers;
using System.Collections.Concurrent;
using System.Threading.Channels;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Audio;
using GalaxyLiveSubtitle.Core.Inference;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using GalaxyLiveSubtitle.Tests.TestSupport;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Inference;

public sealed class SubtitleOrchestratorTests
{
    private static AudioFramePacket CreateSpeechPacket(
        int sampleCount,
        long timestampMs,
        bool isDiscontinuity = false,
        ArrayPool<float>? pool = null)
    {
        var data = new float[sampleCount];
        Array.Fill(data, 0.5f);
        return AudioFramePacket.CreatePooled(data, timestampMs, isDiscontinuity, pool);
    }

    private static AudioFramePacket CreateSilencePacket(
        int sampleCount,
        long timestampMs,
        bool isDiscontinuity = false,
        ArrayPool<float>? pool = null)
    {
        var data = new float[sampleCount];
        return AudioFramePacket.CreatePooled(data, timestampMs, isDiscontinuity, pool);
    }

    [Fact]
    public async Task KoreanUtterance_SkipsTranslationEngineCompletely_AndEmitsFinalKorean()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();
        using var stt = new FakeSttEngine((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|ko|><|NEUTRAL|><|Speech|><|withitn|>오늘 정말 반갑습니다.", null)));
        using var mt = new FakeTranslationEngine((_, _) => Task.FromResult("SHOULD NOT BE CALLED"));

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, timestampMs: 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, timestampMs: 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.Equal(0, mt.CallCount);
        var state = Assert.Single(sink.Events);
        Assert.Equal(SubtitleStage.FinalKorean, state.Stage);
        Assert.Equal(DetectedLanguage.Ko, state.SourceLanguage);
        Assert.Null(state.PreviewSourceText);
        Assert.Equal("오늘 정말 반갑습니다.", state.PrimaryKoreanText);
        Assert.False(state.IsTranslating);
    }

    [Fact]
    public async Task ForeignUtterance_EmitsImmediatePreviewBeforeTranslation_ThenUpdatesWithTranslatedKoreanAndSlidingContext()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();

        var sttCalls = 0;
        using var stt = new FakeSttEngine((_, _) =>
        {
            var n = Interlocked.Increment(ref sttCalls);
            return Task.FromResult(n == 1
                ? new SttTranscriptionResult("<|en|><|HAPPY|><|Speech|>Hello everyone!", null)
                : new SttTranscriptionResult("<|en|><|NEUTRAL|><|Speech|>Welcome back!", null));
        });

        var firstTranslationGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstTranslationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capturedPrompts = new ConcurrentQueue<string>();

        using var mt = new FakeTranslationEngine(async (prompt, ct) =>
        {
            capturedPrompts.Enqueue(prompt);
            if (capturedPrompts.Count == 1)
            {
                firstTranslationStarted.TrySetResult();
                await firstTranslationGate.Task.WaitAsync(ct);
                return "여러분 안녕하세요!";
            }

            return "다시 오신 걸 환영해요!";
        });

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        var runTask = orchestrator.RunAsync(channel.Reader);

        // Utterance 1
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));

        // Wait until translation has started; Stage 1 PreviewOriginal MUST ALREADY be emitted!
        await firstTranslationStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Single(sink.Events);
        var preview1 = sink.Events[0];
        Assert.Equal(SubtitleStage.PreviewOriginal, preview1.Stage);
        Assert.Equal(DetectedLanguage.En, preview1.SourceLanguage);
        Assert.Equal("Hello everyone!", preview1.PreviewSourceText);
        Assert.Null(preview1.PrimaryKoreanText);
        Assert.True(preview1.IsTranslating);

        // Unblock translation 1 and send utterance 2
        firstTranslationGate.SetResult();
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 1_000));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 1_400));
        channel.Writer.Complete();
        await runTask;

        Assert.Equal(4, sink.Events.Count);
        var translated1 = sink.Events[1];
        Assert.Equal(preview1.UtteranceId, translated1.UtteranceId);
        Assert.Equal(SubtitleStage.Translated, translated1.Stage);
        Assert.Equal("Hello everyone!", translated1.PreviewSourceText);
        Assert.Equal("여러분 안녕하세요!", translated1.PrimaryKoreanText);
        Assert.False(translated1.IsTranslating);

        var translated2 = sink.Events[3];
        Assert.Equal(SubtitleStage.Translated, translated2.Stage);
        Assert.Equal("다시 오신 걸 환영해요!", translated2.PrimaryKoreanText);

        // Second translation prompt MUST contain utterance 1 sliding context
        var prompts = capturedPrompts.ToArray();
        Assert.Equal(2, prompts.Length);
        Assert.Contains("Hello everyone!", prompts[1]);
        Assert.Contains("여러분 안녕하세요!", prompts[1]);
        Assert.Contains("Welcome back!", prompts[1]);
    }

    [Fact]
    public async Task VolatileFadeOut_StaysVisibleAt3400Ms_AndFadesOutExactlyAt3500Ms()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();
        using var stt = new FakeSttEngine((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|ko|><|Speech|>잠시 뒤 사라집니다.", null)));

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.Single(sink.Events);
        Assert.Equal(SubtitleStage.FinalKorean, sink.Events[0].Stage);

        // Advance 3,400 ms -> MUST NOT fade out yet
        time.Advance(TimeSpan.FromMilliseconds(3_400));
        Assert.Single(sink.Events);

        // Advance final 100 ms (total 3,500 ms) -> MUST fade out deterministically
        time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(2, sink.Events.Count);
        Assert.Equal(SubtitleStage.FadedOut, sink.Events[1].Stage);
        Assert.Equal(sink.Events[0].UtteranceId, sink.Events[1].UtteranceId);
        Assert.Null(sink.Events[1].PrimaryKoreanText);
        Assert.Null(sink.Events[1].PreviewSourceText);
    }

    [Fact]
    public async Task NewSubtitleBefore3500Ms_CancelsPreviousFadeOutTimerAndResetsCountdown()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();

        var sttCount = 0;
        using var stt = new FakeSttEngine((_, _) =>
        {
            var n = Interlocked.Increment(ref sttCount);
            return Task.FromResult(new SttTranscriptionResult($"<|ko|><|Speech|>대사 {n}", null));
        });

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        var runTask = orchestrator.RunAsync(channel.Reader);

        // Utterance 1
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        await sink.WaitForCountAsync(1);

        // Wait 2,000 ms (less than 3,500 ms)
        time.Advance(TimeSpan.FromMilliseconds(2_000));
        Assert.Single(sink.Events);

        // Utterance 2 arrives -> must reset timer to +3,500 ms from NOW
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 2_000));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 2_400));
        channel.Writer.Complete();
        await runTask;

        Assert.Equal(2, sink.Events.Count);

        // Advance 2,000 ms (4,000 ms since utterance 1, but only 2,000 ms since utterance 2) -> NO fade-out!
        time.Advance(TimeSpan.FromMilliseconds(2_000));
        Assert.Equal(2, sink.Events.Count);

        // Advance 1,400 ms (3,400 ms since utterance 2) -> still NO fade-out!
        time.Advance(TimeSpan.FromMilliseconds(1_400));
        Assert.Equal(2, sink.Events.Count);

        // Advance 100 ms (3,500 ms since utterance 2) -> FadedOut for utterance 2!
        time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(3, sink.Events.Count);
        Assert.Equal(SubtitleStage.FadedOut, sink.Events[2].Stage);
        Assert.Equal(sink.Events[1].UtteranceId, sink.Events[2].UtteranceId);
    }

    [Fact]
    public async Task DiscontinuityPacket_FlushesVadChunkerContextAndTimer_AndProcessesPostSeekAudio()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();

        var sttCalls = 0;
        using var stt = new FakeSttEngine((_, _) =>
        {
            var n = Interlocked.Increment(ref sttCalls);
            return Task.FromResult(n == 1
                ? new SttTranscriptionResult("<|en|><|Speech|>Pre-seek dialogue", null)
                : new SttTranscriptionResult("<|en|><|Speech|>Post-seek dialogue", null));
        });

        var capturedPrompts = new ConcurrentQueue<string>();
        using var mt = new FakeTranslationEngine((prompt, _) =>
        {
            capturedPrompts.Enqueue(prompt);
            return Task.FromResult(capturedPrompts.Count == 1 ? "시크 전 대사" : "시크 후 대사");
        });

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();

        // Complete utterance 1 so sliding context & fade timer are active
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        // Partial un-flushed speech before seek
        await channel.Writer.WriteAsync(CreateSpeechPacket(4_800, 800));
        // Discontinuity packet carrying new post-seek speech (6,400 samples)
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 5_000, isDiscontinuity: true));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 5_400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.True(vad.ResetCount >= 1);
        Assert.Contains(sink.Events, e => e.Stage == SubtitleStage.Cleared);

        var prompts = capturedPrompts.ToArray();
        Assert.Equal(2, prompts.Length);
        // Post-seek prompt must NOT contain pre-seek context!
        Assert.DoesNotContain("Pre-seek dialogue", prompts[1]);
        Assert.DoesNotContain("시크 전 대사", prompts[1]);
        Assert.Contains("Post-seek dialogue", prompts[1]);
    }

    [Fact]
    public async Task NotifySeekDuringActiveTranslation_CancelsInFlightTranslation_AndEmitsClearedWithoutStaleOutput()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();
        using var stt = new FakeSttEngine((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|ja|><|Speech|>古いシーンのセリフ", null)));

        var translationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var translationWasCancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var mt = new FakeTranslationEngine(async (_, ct) =>
        {
            translationStarted.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return "오래된 장면 번역";
            }
            catch (OperationCanceledException)
            {
                translationWasCancelled.TrySetResult(true);
                throw;
            }
        });

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        var runTask = orchestrator.RunAsync(channel.Reader);

        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));

        await translationStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // User drags seek bar mid-translation!
        orchestrator.NotifySeek();

        Assert.True(await translationWasCancelled.Task.WaitAsync(TimeSpan.FromSeconds(3)));

        channel.Writer.Complete();
        await runTask;

        // Must emit PreviewOriginal -> Cleared, and NEVER emit stale Translated or FadedOut
        Assert.Equal(SubtitleStage.PreviewOriginal, sink.Events[0].Stage);
        Assert.Equal(SubtitleStage.Cleared, sink.Events[^1].Stage);
        Assert.DoesNotContain(sink.Events, e => e.Stage == SubtitleStage.Translated);

        time.Advance(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(sink.Events, e => e.Stage == SubtitleStage.FadedOut);
    }

    [Fact]
    public async Task RunAsync_AlwaysReturnsPooledAudioFrameBuffers_IncludingDiscontinuityFrames()
    {
        var pool = new TrackingArrayPool();
        var sink = new RecordingSink();
        using var vad = new AmplitudeVadEngine();
        using var stt = new FakeSttEngine((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|ko|><|Speech|>메모리 풀 확인", null)));

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0, pool: pool));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400, pool: pool));
        await channel.Writer.WriteAsync(CreateSpeechPacket(3_200, 2_000, isDiscontinuity: true, pool: pool));
        await channel.Writer.WriteAsync(AudioFramePacket.CreateDiscontinuityMarker(3_000));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.Equal(3, pool.RentCount);
        Assert.Equal(pool.RentCount, pool.ReturnCount);
    }

    [Fact]
    public async Task HotSwapCoordinatorIntegration_DrainsInFlightInferenceBeforeDisposingOldEngine_AndResumesWithNewEngine()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        var timeline = new ConcurrentQueue<string>();

        var firstTranslateEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFirstTranslateToFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var factory = new HotSwapTestFactory(timeline, firstTranslateEntered, allowFirstTranslateToFinish);
        using var orchestrator = new SubtitleOrchestrator(sink, timeProvider: time);
        using var coordinator = new EngineHotSwapCoordinator(factory, orchestrator);
        orchestrator.AttachCoordinator(coordinator);

        var (vadRec, vadDesc) = TestModelFixtures.CreateModelFixture("silero-vad", ModelCategory.Vad, ModelEngineType.SherpaOnnx);
        var (sttRec, sttDesc) = TestModelFixtures.CreateModelFixture("sensevoice", ModelCategory.Stt, ModelEngineType.SherpaOnnx);
        var (mtV1Rec, mtV1Desc) = TestModelFixtures.CreateModelFixture("mt-v1", ModelCategory.Mt, ModelEngineType.LlamaCpp);
        var (mtV2Rec, mtV2Desc) = TestModelFixtures.CreateModelFixture("mt-v2", ModelCategory.Mt, ModelEngineType.LlamaCpp);

        await coordinator.SwapVadEngineAsync(vadRec, vadDesc);
        await coordinator.SwapSttEngineAsync(sttRec, sttDesc);
        await coordinator.SwapTranslationEngineAsync(mtV1Rec, mtV1Desc);

        while (timeline.TryDequeue(out _)) { }

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        var runTask = orchestrator.RunAsync(channel.Reader);

        // Start Utterance 1 on mt-v1
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        await firstTranslateEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Begin Hot-Swap to mt-v2 while Utterance 1 is still inside mt-v1.TranslateAsync!
        var swapTask = coordinator.SwapTranslationEngineAsync(mtV2Rec, mtV2Desc);

        // Give swap a moment to hit PauseAndDrainAsync; mt-v1 MUST NOT be disposed while in-flight!
        await Task.Delay(30);
        Assert.False(swapTask.IsCompleted);
        Assert.DoesNotContain("Dispose:mt-v1", timeline.ToArray());

        // Let Utterance 1 finish -> PauseAndDrainAsync completes -> mt-v1 disposed -> mt-v2 created -> Resume!
        allowFirstTranslateToFinish.SetResult();
        await swapTask.WaitAsync(TimeSpan.FromSeconds(3));

        // Now send Utterance 2 -> MUST use mt-v2!
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 1_000));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 1_400));
        channel.Writer.Complete();
        await runTask;

        var events = timeline.ToArray();
        var finishIndex = Array.IndexOf(events, "FinishTranslate:mt-v1");
        var disposeIndex = Array.IndexOf(events, "Dispose:mt-v1");
        var createV2Index = Array.IndexOf(events, "Create:mt-v2");
        var translateV2Index = Array.IndexOf(events, "FinishTranslate:mt-v2");

        Assert.True(finishIndex >= 0 && disposeIndex > finishIndex, $"Expected FinishTranslate:mt-v1 before Dispose:mt-v1. Timeline: {string.Join(", ", events)}");
        Assert.True(createV2Index > disposeIndex, $"Expected Create:mt-v2 after Dispose:mt-v1. Timeline: {string.Join(", ", events)}");
        Assert.True(translateV2Index > createV2Index, $"Expected FinishTranslate:mt-v2 after Create:mt-v2. Timeline: {string.Join(", ", events)}");
        Assert.Contains(sink.Events, e => e.Stage == SubtitleStage.Translated && e.PrimaryKoreanText == "번역-mt-v2");
    }

    [Fact]
    public async Task ForeignUtterance_WhenTranslationEngineIsNull_EmitsPreviewAndFadesOutSafely()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();
        using var stt = new FakeSttEngine((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|en|><|Speech|>Fallback preview only", null)));

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => null,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        var preview = Assert.Single(sink.Events);
        Assert.Equal(SubtitleStage.PreviewOriginal, preview.Stage);
        Assert.Equal("Fallback preview only", preview.PreviewSourceText);

        time.Advance(TimeSpan.FromMilliseconds(3_500));
        Assert.Equal(2, sink.Events.Count);
        Assert.Equal(SubtitleStage.FadedOut, sink.Events[1].Stage);
    }

    [Fact]
    public async Task RepeatedShortForeignPhrase_HitsLruCacheImmediately_SkippingPreviewAndTranslationEngine()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();

        var sttCalls = 0;
        using var stt = new FakeSttEngine((_, _) =>
        {
            var n = Interlocked.Increment(ref sttCalls);
            return Task.FromResult(n == 1
                ? new SttTranscriptionResult("<|en|><|Speech|>Wait!", null)
                : new SttTranscriptionResult("<|en|><|Speech|>wait...", null));
        });

        using var mt = new FakeTranslationEngine((_, _) => Task.FromResult("잠깐만요!"));

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 1_000));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 1_400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        // Utterance 1: PreviewOriginal -> Translated (cache miss)
        // Utterance 2: Translated directly (cache hit, NO PreviewOriginal!)
        Assert.Equal(1, mt.CallCount);
        Assert.Equal(1, orchestrator.TranslationCache.Hits);
        Assert.Equal(3, sink.Events.Count);
        Assert.Equal(SubtitleStage.PreviewOriginal, sink.Events[0].Stage);
        Assert.Equal(SubtitleStage.Translated, sink.Events[1].Stage);
        Assert.Equal(SubtitleStage.Translated, sink.Events[2].Stage);
        Assert.Equal("wait...", sink.Events[2].PreviewSourceText);
        Assert.Equal("잠깐만요!", sink.Events[2].PrimaryKoreanText);
        Assert.False(sink.Events[2].IsTranslating);
    }

    [Fact]
    public async Task StreamingTranslationEngine_EmitsThrottledIncrementalUpdates_ThenFinalTranslatedAndFadeOut()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();
        using var stt = new FakeSttEngine((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|en|><|Speech|>Good morning everyone!", null)));

        using var streamingMt = new FakeStreamingTranslationEngine((prefix, userTurn, ct) =>
        {
            Assert.Contains("<|im_start|>system", prefix);
            Assert.Contains("Good morning everyone!", userTurn);
            return ProduceTokensAsync(ct);

            async IAsyncEnumerable<string> ProduceTokensAsync(
                [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken tokenCt)
            {
                await Task.Yield();
                tokenCt.ThrowIfCancellationRequested();
                yield return "좋은 ";            // t=0ms -> immediate first token!

                time.Advance(TimeSpan.FromMilliseconds(10));
                await Task.Yield();
                yield return "아침";             // t=10ms -> throttled (< 35ms)

                time.Advance(TimeSpan.FromMilliseconds(30));
                await Task.Yield();
                yield return "입니다, ";         // t=40ms -> emitted!

                time.Advance(TimeSpan.FromMilliseconds(40));
                await Task.Yield();
                yield return "여러분!";          // t=80ms -> emitted!
            }
        });

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => streamingMt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        channel.Writer.Complete();

        await orchestrator.RunAsync(channel.Reader);

        Assert.Equal(SubtitleStage.PreviewOriginal, sink.Events[0].Stage);
        var streamingEvents = sink.Events.Where(e => e.Stage == SubtitleStage.StreamingTranslation).ToArray();
        Assert.Equal(3, streamingEvents.Length); // 1st immediate, 2nd throttled, 3rd & 4th emitted
        Assert.Equal("좋은", streamingEvents[0].PrimaryKoreanText);
        Assert.True(streamingEvents[0].IsTranslating);
        Assert.Equal("좋은 아침입니다,", streamingEvents[1].PrimaryKoreanText);
        Assert.Equal("좋은 아침입니다, 여러분!", streamingEvents[2].PrimaryKoreanText);

        var finalEvent = sink.Events[^1];
        Assert.Equal(SubtitleStage.Translated, finalEvent.Stage);
        Assert.Equal("좋은 아침입니다, 여러분!", finalEvent.PrimaryKoreanText);
        Assert.False(finalEvent.IsTranslating);

        time.Advance(TimeSpan.FromMilliseconds(3_500));
        Assert.Equal(SubtitleStage.FadedOut, sink.Events[^1].Stage);
    }

    [Fact]
    public async Task NotifySeekDuringStreamingTranslation_CancelsStreamImmediately_WithoutStaleTokens()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();
        using var stt = new FakeSttEngine((_, _) =>
            Task.FromResult(new SttTranscriptionResult("<|ja|><|Speech|>ストリーミング中のシーク", null)));

        var firstTokenEmitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamCancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var streamingMt = new FakeStreamingTranslationEngine((_, _, ct) =>
        {
            return ProduceTokensAsync(ct);

            async IAsyncEnumerable<string> ProduceTokensAsync(
                [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken tokenCt)
            {
                yield return "스트리밍 ";
                firstTokenEmitted.TrySetResult();
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), tokenCt);
                }
                catch (OperationCanceledException)
                {
                    streamCancelled.TrySetResult(true);
                    throw;
                }

                yield return "절대 보이면 안 되는 토큰";
            }
        });

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => streamingMt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        var runTask = orchestrator.RunAsync(channel.Reader);

        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));

        await firstTokenEmitted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        orchestrator.NotifySeek();

        Assert.True(await streamCancelled.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        channel.Writer.Complete();
        await runTask;

        Assert.Equal(SubtitleStage.Cleared, sink.Events[^1].Stage);
        Assert.DoesNotContain(sink.Events, e => e.Stage == SubtitleStage.Translated);
        Assert.DoesNotContain(sink.Events, e => e.PrimaryKoreanText?.Contains("절대") == true);
    }

    [Fact]
    public async Task PipelinedExecution_TranscribesNextUtteranceInParallel_WhilePreviousUtteranceIsTranslating()
    {
        var sink = new RecordingSink();
        var time = new FakeTimeProvider();
        using var vad = new AmplitudeVadEngine();

        var sttCalls = 0;
        var secondSttCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stt = new FakeSttEngine((_, _) =>
        {
            var n = Interlocked.Increment(ref sttCalls);
            if (n == 2)
            {
                secondSttCompleted.TrySetResult();
            }

            return Task.FromResult(n == 1
                ? new SttTranscriptionResult("<|ja|><|Speech|>最初の長いセリフです", null)
                : new SttTranscriptionResult("<|ja|><|Speech|>二番目のセリフです", null));
        });

        var firstTranslateEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFirstTranslateFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capturedPrompts = new ConcurrentQueue<string>();

        using var mt = new FakeTranslationEngine(async (prompt, ct) =>
        {
            capturedPrompts.Enqueue(prompt);
            if (capturedPrompts.Count == 1)
            {
                firstTranslateEntered.TrySetResult();
                await allowFirstTranslateFinish.Task.WaitAsync(ct);
                return "첫 번째 긴 대사입니다";
            }

            return "두 번째 대사입니다";
        });

        using var orchestrator = new SubtitleOrchestrator(
            sink,
            vadProvider: () => vad,
            sttProvider: () => stt,
            translationProvider: () => mt,
            timeProvider: time);

        var channel = Channel.CreateUnbounded<AudioFramePacket>();
        var runTask = orchestrator.RunAsync(channel.Reader);

        // Utterance 1 enters Stage 2 MT and blocks on gate
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 0));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 400));
        await firstTranslateEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Feed Utterance 2 while Utterance 1 is STILL translating!
        await channel.Writer.WriteAsync(CreateSpeechPacket(6_400, 1_000));
        await channel.Writer.WriteAsync(CreateSilencePacket(6_400, 1_400));

        // Stage 1 MUST complete Utterance 2 STT in parallel BEFORE Utterance 1 MT is unblocked!
        await secondSttCompleted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(2, Volatile.Read(ref sttCalls));
        Assert.False(allowFirstTranslateFinish.Task.IsCompleted);

        // Release Utterance 1 MT -> both translate in strict display order with sliding context preserved
        allowFirstTranslateFinish.SetResult();
        channel.Writer.Complete();
        await runTask;

        Assert.Equal(4, sink.Events.Count);
        Assert.Equal(SubtitleStage.PreviewOriginal, sink.Events[0].Stage);
        Assert.Equal(SubtitleStage.Translated, sink.Events[1].Stage);
        Assert.Equal("첫 번째 긴 대사입니다", sink.Events[1].PrimaryKoreanText);
        Assert.Equal(SubtitleStage.PreviewOriginal, sink.Events[2].Stage);
        Assert.Equal(SubtitleStage.Translated, sink.Events[3].Stage);
        Assert.Equal("두 번째 대사입니다", sink.Events[3].PrimaryKoreanText);

        var prompts = capturedPrompts.ToArray();
        Assert.Equal(2, prompts.Length);
        Assert.Contains("最初の長いセリフです", prompts[1]);
        Assert.Contains("첫 번째 긴 대사입니다", prompts[1]);
    }

    private sealed class FakeStreamingTranslationEngine(
        Func<string, string, CancellationToken, IAsyncEnumerable<string>> streamFactory,
        string modelId = "fake-streaming-mt") : IStreamingTranslationEngine
    {
        public string ModelId => modelId;

        public Task<string> TranslateAsync(string prompt, CancellationToken ct = default)
            => throw new NotSupportedException("Streaming path should be used.");

        public IAsyncEnumerable<string> TranslateStreamingAsync(
            string systemPrefix,
            string userTurnPrompt,
            CancellationToken ct = default)
            => streamFactory(systemPrefix, userTurnPrompt, ct);

        public void Dispose() { }
    }

    private sealed class RecordingSink : ISubtitleDisplaySink
    {
        private readonly Lock _lock = new();
        private readonly List<SubtitleState> _events = [];
        private readonly List<(int Target, TaskCompletionSource Tcs)> _waiters = [];

        public IReadOnlyList<SubtitleState> Events
        {
            get
            {
                lock (_lock)
                {
                    return [.. _events];
                }
            }
        }

        public void OnSubtitleChanged(SubtitleState state)
        {
            List<TaskCompletionSource>? toSignal = null;
            lock (_lock)
            {
                _events.Add(state);
                for (var i = _waiters.Count - 1; i >= 0; i--)
                {
                    if (_events.Count >= _waiters[i].Target)
                    {
                        toSignal ??= [];
                        toSignal.Add(_waiters[i].Tcs);
                        _waiters.RemoveAt(i);
                    }
                }
            }

            if (toSignal is not null)
            {
                foreach (var tcs in toSignal)
                {
                    tcs.TrySetResult();
                }
            }
        }

        public Task WaitForCountAsync(int targetCount, TimeSpan? timeout = null)
        {
            TaskCompletionSource tcs;
            lock (_lock)
            {
                if (_events.Count >= targetCount)
                {
                    return Task.CompletedTask;
                }

                tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add((targetCount, tcs));
            }

            return tcs.Task.WaitAsync(timeout ?? TimeSpan.FromSeconds(3));
        }
    }

    private sealed class AmplitudeVadEngine : IVadEngine
    {
        public int ResetCount { get; private set; }
        public string ModelId => "amplitude-vad";

        public bool IsSpeechDetected(ReadOnlySpan<float> samples16kMono)
        {
            foreach (var sample in samples16kMono)
            {
                if (MathF.Abs(sample) > 0.05f)
                {
                    return true;
                }
            }

            return false;
        }

        public void Reset() => ResetCount++;
        public void Dispose() { }
    }

    private sealed class FakeSttEngine(
        Func<ReadOnlyMemory<float>, CancellationToken, Task<SttTranscriptionResult>> handler,
        string modelId = "fake-stt") : ISttEngine
    {
        public string ModelId => modelId;

        public Task<SttTranscriptionResult> TranscribeAsync(ReadOnlyMemory<float> samples16kMono, CancellationToken ct = default)
            => handler(samples16kMono, ct);

        public void Dispose() { }
    }

    private sealed class FakeTranslationEngine(
        Func<string, CancellationToken, Task<string>> handler,
        string modelId = "fake-mt") : ITranslationEngine
    {
        private int _callCount;
        public int CallCount => Volatile.Read(ref _callCount);
        public string ModelId => modelId;

        public Task<string> TranslateAsync(string prompt, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _callCount);
            return handler(prompt, ct);
        }

        public void Dispose() { }
    }

    private sealed class HotSwapTestFactory(
        ConcurrentQueue<string> timeline,
        TaskCompletionSource firstTranslateEntered,
        TaskCompletionSource allowFirstTranslateToFinish) : IEngineFactory
    {
        public Task<IVadEngine> CreateVadEngineAsync(InstalledModelRecord model, ModelDescriptor descriptor, CancellationToken ct = default)
            => Task.FromResult<IVadEngine>(new AmplitudeVadEngine());

        public Task<ISttEngine> CreateSttEngineAsync(InstalledModelRecord model, ModelDescriptor descriptor, CancellationToken ct = default)
            => Task.FromResult<ISttEngine>(new FakeSttEngine((_, _) =>
                Task.FromResult(new SttTranscriptionResult("<|en|><|Speech|>Hot swap line", null)), model.ModelId));

        public Task<ITranslationEngine> CreateTranslationEngineAsync(InstalledModelRecord model, ModelDescriptor descriptor, CancellationToken ct = default)
        {
            timeline.Enqueue($"Create:{model.ModelId}");
            return Task.FromResult<ITranslationEngine>(new TrackedMtEngine(
                model.ModelId,
                timeline,
                model.ModelId == "mt-v1" ? firstTranslateEntered : null,
                model.ModelId == "mt-v1" ? allowFirstTranslateToFinish : null));
        }

        private sealed class TrackedMtEngine(
            string modelId,
            ConcurrentQueue<string> timeline,
            TaskCompletionSource? onEnter,
            TaskCompletionSource? gate) : ITranslationEngine
        {
            public string ModelId => modelId;

            public async Task<string> TranslateAsync(string prompt, CancellationToken ct = default)
            {
                onEnter?.TrySetResult();
                if (gate is not null)
                {
                    await gate.Task.WaitAsync(ct);
                }

                timeline.Enqueue($"FinishTranslate:{modelId}");
                return $"번역-{modelId}";
            }

            public void Dispose() => timeline.Enqueue($"Dispose:{modelId}");
        }
    }
}
