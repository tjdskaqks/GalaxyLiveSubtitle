using System.Buffers;

namespace GalaxyLiveSubtitle.Tests.TestSupport;

internal sealed class TrackingArrayPool : ArrayPool<float>
{
    private int _rentCount;
    private int _returnCount;

    public int RentCount => Volatile.Read(ref _rentCount);
    public int ReturnCount => Volatile.Read(ref _returnCount);

    public override float[] Rent(int minimumLength)
    {
        Interlocked.Increment(ref _rentCount);
        return Shared.Rent(minimumLength);
    }

    public override void Return(float[] array, bool clearArray = false)
    {
        Interlocked.Increment(ref _returnCount);
        Shared.Return(array, clearArray);
    }
}
