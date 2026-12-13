using System.Buffers.Binary;

namespace GalaxyLiveSubtitle.Tests.TestSupport;

internal static class TestAudioSignals
{
    public static byte[] CreateStereoPcm16SineBytes(
        int frames,
        int sampleRateHz = 48_000,
        double frequencyHz = 1_000.0,
        short peak = 16_000)
    {
        var bytes = new byte[frames * 2 * sizeof(short)];
        for (var i = 0; i < frames; i++)
        {
            var sample = (short)(Math.Sin(2.0 * Math.PI * frequencyHz * i / sampleRateHz) * peak);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan((i * 2) * 2, 2), sample);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan((i * 2 + 1) * 2, 2), sample);
        }

        return bytes;
    }

    public static float[] CreateStereoFloatSine(
        int frames,
        int sampleRateHz = 48_000,
        double frequencyHz = 1_000.0,
        float amplitude = 1.0f,
        bool invertRight = false)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var s = MathF.Sin((float)(2.0 * Math.PI * frequencyHz * i / sampleRateHz)) * amplitude;
            samples[i * 2] = s;
            samples[i * 2 + 1] = invertRight ? -s : s;
        }

        return samples;
    }

    public static float[] CreateMonoFloatSine(
        int frames,
        int sampleRateHz = 48_000,
        double frequencyHz = 1_000.0,
        float amplitude = 1.0f)
    {
        var samples = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            samples[i] = MathF.Sin((float)(2.0 * Math.PI * frequencyHz * i / sampleRateHz)) * amplitude;
        }

        return samples;
    }

    public static float[] CreateAlternatingAmplitude(float amplitude, int length = 320)
    {
        var samples = new float[length];
        for (var i = 0; i < length; i++)
        {
            samples[i] = (i % 2 == 0) ? amplitude : -amplitude;
        }

        return samples;
    }
}
