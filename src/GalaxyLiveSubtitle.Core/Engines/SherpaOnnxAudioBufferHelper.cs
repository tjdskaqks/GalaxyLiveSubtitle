using System.Runtime.InteropServices;

namespace GalaxyLiveSubtitle.Core.Engines;

/// <summary>
/// Zero-copy waveform helper avoiding redundant 16kHz float[] heap copies before Sherpa-ONNX P/Invoke calls
/// when the incoming <see cref="ReadOnlyMemory{T}"/> is already backed by an exact-length array.
/// </summary>
public static class SherpaOnnxAudioBufferHelper
{
    public static float[] AsExactArray(ReadOnlyMemory<float> samples)
    {
        if (MemoryMarshal.TryGetArray(samples, out var segment) &&
            segment.Array is not null &&
            segment.Offset == 0 &&
            segment.Count == segment.Array.Length)
        {
            return segment.Array;
        }

        return samples.ToArray();
    }
}

/// <summary>
/// Zero-allocation fixed-window accumulator feeding exact Silero VAD v5 windows (512 samples)
/// from arbitrary Android AudioRecord frame sizes (e.g., 320 samples / 20ms or 640 samples / 40ms).
/// </summary>
public sealed class VadWindowAccumulator
{
    private readonly float[] _window;
    private int _pendingCount;

    public VadWindowAccumulator(int windowSize = 512)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowSize);
        _window = new float[windowSize];
    }

    public int WindowSize => _window.Length;

    public int PendingCount => _pendingCount;

    public int Feed(ReadOnlySpan<float> samples, Action<float[]> onFullWindow)
    {
        ArgumentNullException.ThrowIfNull(onFullWindow);

        var offset = 0;
        var emitted = 0;
        while (offset < samples.Length)
        {
            var needed = _window.Length - _pendingCount;
            var toCopy = Math.Min(needed, samples.Length - offset);
            samples.Slice(offset, toCopy).CopyTo(_window.AsSpan(_pendingCount, toCopy));
            _pendingCount += toCopy;
            offset += toCopy;

            if (_pendingCount == _window.Length)
            {
                _pendingCount = 0;
                onFullWindow(_window);
                emitted++;
            }
        }

        return emitted;
    }

    public void Reset()
    {
        _pendingCount = 0;
    }
}
