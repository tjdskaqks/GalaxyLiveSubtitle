using GalaxyLiveSubtitle.Core.Models;
using GalaxyLiveSubtitle.Core.Ui;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Ui;

public sealed class ActiveDownloadTrackerTests
{
    [Fact]
    public void BeginAndReportProgress_TracksActiveDownloadAndExposesSnapshot()
    {
        var tracker = new ActiveDownloadTracker();
        Assert.False(tracker.HasActiveDownloads);
        Assert.Equal(0, tracker.Count);

        var initial = new DownloadProgress("haas-ja-v1.0-int8", "encoder.int8.onnx", 0, 1000, 0, DownloadPhase.CheckingStorage);
        var token = tracker.BeginTransfer("haas-ja-v1.0-int8", initial);

        Assert.True(tracker.HasActiveDownloads);
        Assert.Equal(1, tracker.Count);

        var mid = new DownloadProgress("haas-ja-v1.0-int8", "encoder.int8.onnx", 500, 1000, 50, DownloadPhase.Downloading);
        Assert.True(tracker.TryReportProgress("haas-ja-v1.0-int8", token, mid));

        var snapshot = tracker.GetSnapshot();
        Assert.Single(snapshot);
        Assert.Equal(50, snapshot["haas-ja-v1.0-int8"].Percentage);
    }

    [Fact]
    public void LateProgressAfterCompleteTransfer_IsIgnored_AndNeverReinsertsFinishedModel()
    {
        var tracker = new ActiveDownloadTracker();
        var modelId = "hy-mt3-1.8b-q8_0";
        var initial = new DownloadProgress(modelId, "model.gguf", 0, 2000, 0, DownloadPhase.CheckingStorage);
        var token = tracker.BeginTransfer(modelId, initial);

        tracker.CompleteTransfer(modelId, token);
        Assert.False(tracker.HasActiveDownloads);
        Assert.Equal(0, tracker.Count);

        // Simulate late Progress<DownloadProgress> callback posted from ThreadPool after finally completed.
        var lateCompleted = new DownloadProgress(modelId, "model.gguf", 2000, 2000, 100, DownloadPhase.Completed);
        Assert.False(tracker.TryReportProgress(modelId, token, lateCompleted));

        Assert.False(tracker.HasActiveDownloads);
        Assert.Equal(0, tracker.Count);
        Assert.Empty(tracker.GetSnapshot());
    }

    [Fact]
    public void StaleTokenFromPreviousTransfer_CannotOverwriteOrCompleteNewTransferForSameModel()
    {
        var tracker = new ActiveDownloadTracker();
        var modelId = "whisper-large-v3-turbo-int8";
        var token1 = tracker.BeginTransfer(
            modelId,
            new DownloadProgress(modelId, "encoder.onnx", 0, 1000, 0, DownloadPhase.CheckingStorage));
        tracker.CompleteTransfer(modelId, token1);

        var token2 = tracker.BeginTransfer(
            modelId,
            new DownloadProgress(modelId, "encoder.onnx", 100, 1000, 10, DownloadPhase.Downloading));

        // Late callback from transfer 1 must NOT overwrite transfer 2 or clear it
        Assert.False(tracker.TryReportProgress(
            modelId,
            token1,
            new DownloadProgress(modelId, "encoder.onnx", 1000, 1000, 100, DownloadPhase.Completed)));
        tracker.CompleteTransfer(modelId, token1);

        Assert.True(tracker.HasActiveDownloads);
        Assert.Equal(10, tracker.GetSnapshot()[modelId].Percentage);

        tracker.CompleteTransfer(modelId, token2);
        Assert.False(tracker.HasActiveDownloads);
    }

    [Fact]
    public void MultiModelPresetBatchDownloads_FinishWithZeroActiveDownloadsSoPresetSwitchStaysEnabled()
    {
        var tracker = new ActiveDownloadTracker();
        string[] preset1Models = ["silero-vad-int8", "haas-ja-v1.0-int8", "hy-mt3-1.8b-q8_0"];
        string[] preset2Models = ["reazonspeech-k2-v2-ja-en-int8", "hy-mt3-1.8b-q4_k_m"];

        var lateCallbacks = new List<Action>();

        foreach (var modelId in preset1Models.Concat(preset2Models))
        {
            var token = tracker.BeginTransfer(
                modelId,
                new DownloadProgress(modelId, $"{modelId}.bin", 0, 100, 0, DownloadPhase.Downloading));

            var capturedId = modelId;
            lateCallbacks.Add(() => tracker.TryReportProgress(
                capturedId,
                token,
                new DownloadProgress(capturedId, $"{capturedId}.bin", 100, 100, 100, DownloadPhase.Completed)));

            tracker.CompleteTransfer(modelId, token);
        }

        // Fire all late ThreadPool callbacks AFTER both presets finished downloading
        foreach (var cb in lateCallbacks)
        {
            cb();
        }

        Assert.False(tracker.HasActiveDownloads);
        Assert.Equal(0, tracker.Count);
    }
}
