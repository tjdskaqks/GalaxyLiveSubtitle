using System.Collections.Concurrent;
using GalaxyLiveSubtitle.Core.Abstractions;
using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Services;
using GalaxyLiveSubtitle.Tests.TestSupport;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Models;

public sealed class EngineHotSwapCoordinatorTests
{
    [Fact]
    public async Task SwapSttEngineAsync_EnforcesStrictInvariant_PauseThenDisposeOldThenCreateNewThenResume()
    {
        var timeline = new ConcurrentQueue<string>();
        var gate = new RecordingGate(timeline);
        var factory = new RecordingEngineFactory(timeline);
        using var coordinator = new EngineHotSwapCoordinator(factory, gate);

        var (rec1, desc1) = TestModelFixtures.CreateModelFixture("stt-v1", ModelCategory.Stt, ModelEngineType.SherpaOnnx);
        var (rec2, desc2) = TestModelFixtures.CreateModelFixture("stt-v2", ModelCategory.Stt, ModelEngineType.SherpaOnnx);

        await coordinator.SwapSttEngineAsync(rec1, desc1);
        Assert.Equal("stt-v1", coordinator.ActiveSttModelId);

        // Clear timeline to inspect the hot-swap sequence cleanly
        while (timeline.TryDequeue(out _)) { }

        await coordinator.SwapSttEngineAsync(rec2, desc2);

        Assert.Equal("stt-v2", coordinator.ActiveSttModelId);
        Assert.Equal(
            ["Pause", "Dispose:stt-v1", "Create:stt-v2", "Resume"],
            timeline.ToArray());
    }

    [Fact]
    public async Task SwapTranslationEngineAsync_LoadFailure_ResumesGateLeavesSafeNullAndRaisesSwapFailed()
    {
        var timeline = new ConcurrentQueue<string>();
        var gate = new RecordingGate(timeline);
        var failNext = false;
        var factory = new RecordingEngineFactory(timeline, shouldFailMt: () => failNext);
        using var coordinator = new EngineHotSwapCoordinator(factory, gate);

        EngineSwapFailedEventArgs? failedArgs = null;
        coordinator.SwapFailed += (_, e) => failedArgs = e;

        var (rec1, desc1) = TestModelFixtures.CreateModelFixture("hy-mt-v1", ModelCategory.Mt, ModelEngineType.LlamaCpp);
        var (recBad, descBad) = TestModelFixtures.CreateModelFixture("broken-mt", ModelCategory.Mt, ModelEngineType.LlamaCpp);
        var (rec2, desc2) = TestModelFixtures.CreateModelFixture("qwen-mt-v2", ModelCategory.Mt, ModelEngineType.LlamaCpp);

        await coordinator.SwapTranslationEngineAsync(rec1, desc1);
        Assert.Equal("hy-mt-v1", coordinator.ActiveTranslationModelId);

        while (timeline.TryDequeue(out _)) { }
        failNext = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            coordinator.SwapTranslationEngineAsync(recBad, descBad));

        // Old engine was disposed before load attempt, gate was resumed in finally, and active engine is safely null
        Assert.Null(coordinator.ActiveTranslationEngine);
        Assert.Null(coordinator.ActiveTranslationModelId);
        Assert.NotNull(failedArgs);
        Assert.Equal(ModelCategory.Mt, failedArgs!.Category);
        Assert.Equal("broken-mt", failedArgs.ModelId);
        Assert.Equal(["Pause", "Dispose:hy-mt-v1", "Fail:broken-mt", "Resume"], timeline.ToArray());

        // Subsequent swap still succeeds without deadlock
        failNext = false;
        await coordinator.SwapTranslationEngineAsync(rec2, desc2);
        Assert.Equal("qwen-mt-v2", coordinator.ActiveTranslationModelId);
    }

    [Fact]
    public async Task ConcurrentSwaps_AreSerializedStrictlyWithoutOverlapping()
    {
        var activeSwaps = 0;
        var maxConcurrentSwaps = 0;
        var timeline = new ConcurrentQueue<string>();
        var gate = new RecordingGate(timeline);
        var factory = new RecordingEngineFactory(
            timeline,
            onCreateAsync: async ct =>
            {
                var current = Interlocked.Increment(ref activeSwaps);
                InterlockedMax(ref maxConcurrentSwaps, current);
                await Task.Delay(40, ct);
                Interlocked.Decrement(ref activeSwaps);
            });

        using var coordinator = new EngineHotSwapCoordinator(factory, gate);

        var (vadRec, vadDesc) = TestModelFixtures.CreateModelFixture("vad-v5", ModelCategory.Vad, ModelEngineType.SherpaOnnx);
        var (sttRec, sttDesc) = TestModelFixtures.CreateModelFixture("stt-v1", ModelCategory.Stt, ModelEngineType.SherpaOnnx);
        var (mtRec, mtDesc) = TestModelFixtures.CreateModelFixture("mt-v1", ModelCategory.Mt, ModelEngineType.LlamaCpp);

        await Task.WhenAll(
            coordinator.SwapVadEngineAsync(vadRec, vadDesc),
            coordinator.SwapSttEngineAsync(sttRec, sttDesc),
            coordinator.SwapTranslationEngineAsync(mtRec, mtDesc));

        Assert.Equal(1, maxConcurrentSwaps);
        Assert.Equal("vad-v5", coordinator.ActiveVadEngine?.ModelId);
        Assert.Equal("stt-v1", coordinator.ActiveSttModelId);
        Assert.Equal("mt-v1", coordinator.ActiveTranslationModelId);
        Assert.Equal(3, gate.PauseCount);
        Assert.Equal(3, gate.ResumeCount);
    }

    [Fact]
    public async Task Dispose_ReleasesAllActiveEngines()
    {
        var timeline = new ConcurrentQueue<string>();
        var gate = new RecordingGate(timeline);
        var factory = new RecordingEngineFactory(timeline);
        var coordinator = new EngineHotSwapCoordinator(factory, gate);

        var (vadRec, vadDesc) = TestModelFixtures.CreateModelFixture("vad-1", ModelCategory.Vad, ModelEngineType.SherpaOnnx);
        var (sttRec, sttDesc) = TestModelFixtures.CreateModelFixture("stt-1", ModelCategory.Stt, ModelEngineType.SherpaOnnx);
        var (mtRec, mtDesc) = TestModelFixtures.CreateModelFixture("mt-1", ModelCategory.Mt, ModelEngineType.LlamaCpp);

        await coordinator.SwapVadEngineAsync(vadRec, vadDesc);
        await coordinator.SwapSttEngineAsync(sttRec, sttDesc);
        await coordinator.SwapTranslationEngineAsync(mtRec, mtDesc);

        while (timeline.TryDequeue(out _)) { }
        coordinator.Dispose();

        var events = timeline.ToArray();
        Assert.Contains("Dispose:vad-1", events);
        Assert.Contains("Dispose:stt-1", events);
        Assert.Contains("Dispose:mt-1", events);
        Assert.Null(coordinator.ActiveVadEngine);
        Assert.Null(coordinator.ActiveSttEngine);
        Assert.Null(coordinator.ActiveTranslationEngine);
    }

    [Fact]
    public async Task SwapSttEngineAsync_MismatchedCategory_ThrowsArgumentExceptionWithoutPausingGate()
    {
        var timeline = new ConcurrentQueue<string>();
        var gate = new RecordingGate(timeline);
        var factory = new RecordingEngineFactory(timeline);
        using var coordinator = new EngineHotSwapCoordinator(factory, gate);

        var (vadRec, vadDesc) = TestModelFixtures.CreateModelFixture("vad-wrong", ModelCategory.Vad, ModelEngineType.SherpaOnnx);

        await Assert.ThrowsAsync<ArgumentException>(() => coordinator.SwapSttEngineAsync(vadRec, vadDesc));
        Assert.Equal(0, gate.PauseCount);
        Assert.Equal(0, gate.ResumeCount);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        do
        {
            current = Volatile.Read(ref target);
            if (value <= current) return;
        }
        while (Interlocked.CompareExchange(ref target, value, current) != current);
    }

    internal sealed class RecordingGate(ConcurrentQueue<string> timeline) : IPipelineExecutionGate
    {
        public int PauseCount => _pauseCount;
        public int ResumeCount => _resumeCount;
        private int _pauseCount;
        private int _resumeCount;

        public Task PauseAndDrainAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref _pauseCount);
            timeline.Enqueue("Pause");
            return Task.CompletedTask;
        }

        public void Resume()
        {
            Interlocked.Increment(ref _resumeCount);
            timeline.Enqueue("Resume");
        }
    }

    internal sealed class RecordingEngineFactory(
        ConcurrentQueue<string> timeline,
        Func<bool>? shouldFailMt = null,
        Func<CancellationToken, Task>? onCreateAsync = null) : IEngineFactory
    {
        public async Task<IVadEngine> CreateVadEngineAsync(InstalledModelRecord model, ModelDescriptor descriptor, CancellationToken ct = default)
        {
            if (onCreateAsync is not null) await onCreateAsync(ct);
            timeline.Enqueue($"Create:{model.ModelId}");
            return new FakeVadEngine(model.ModelId, timeline);
        }

        public async Task<ISttEngine> CreateSttEngineAsync(InstalledModelRecord model, ModelDescriptor descriptor, CancellationToken ct = default)
        {
            if (onCreateAsync is not null) await onCreateAsync(ct);
            timeline.Enqueue($"Create:{model.ModelId}");
            return new FakeSttEngine(model.ModelId, timeline);
        }

        public async Task<ITranslationEngine> CreateTranslationEngineAsync(InstalledModelRecord model, ModelDescriptor descriptor, CancellationToken ct = default)
        {
            if (onCreateAsync is not null) await onCreateAsync(ct);
            if (shouldFailMt?.Invoke() == true)
            {
                timeline.Enqueue($"Fail:{model.ModelId}");
                throw new InvalidOperationException($"Simulated native load failure for {model.ModelId}");
            }

            timeline.Enqueue($"Create:{model.ModelId}");
            return new FakeMtEngine(model.ModelId, timeline);
        }
    }

    private sealed class FakeVadEngine(string modelId, ConcurrentQueue<string> timeline) : IVadEngine
    {
        public string ModelId => modelId;
        public bool IsSpeechDetected(ReadOnlySpan<float> samples16kMono) => true;
        public void Reset() { }
        public void Dispose() => timeline.Enqueue($"Dispose:{modelId}");
    }

    private sealed class FakeSttEngine(string modelId, ConcurrentQueue<string> timeline) : ISttEngine
    {
        public string ModelId => modelId;
        public Task<SttTranscriptionResult> TranscribeAsync(ReadOnlyMemory<float> samples16kMono, CancellationToken ct = default)
            => Task.FromResult(new SttTranscriptionResult("hello", "en"));
        public void Dispose() => timeline.Enqueue($"Dispose:{modelId}");
    }

    private sealed class FakeMtEngine(string modelId, ConcurrentQueue<string> timeline) : ITranslationEngine
    {
        public string ModelId => modelId;
        public Task<string> TranslateAsync(string prompt, CancellationToken ct = default)
            => Task.FromResult("안녕");
        public void Dispose() => timeline.Enqueue($"Dispose:{modelId}");
    }

    [Fact]
    public async Task UnloadSlotAsync_PausesDisposesClearsAndResumesInOrder()
    {
        var timeline = new ConcurrentQueue<string>();
        var gate = new RecordingGate(timeline);
        var factory = new RecordingEngineFactory(timeline);
        using var coordinator = new EngineHotSwapCoordinator(factory, gate);

        var (rec, desc) = TestModelFixtures.CreateModelFixture("mt-unload", ModelCategory.Mt, ModelEngineType.LlamaCpp);
        await coordinator.SwapTranslationEngineAsync(rec, desc);
        Assert.Equal("mt-unload", coordinator.ActiveTranslationModelId);

        while (timeline.TryDequeue(out _)) { }

        await coordinator.UnloadSlotAsync(ModelCategory.Mt);

        Assert.Null(coordinator.ActiveTranslationEngine);
        Assert.Null(coordinator.ActiveTranslationModelId);
        Assert.Equal(["Pause", "Dispose:mt-unload", "Resume"], timeline.ToArray());
    }
}
