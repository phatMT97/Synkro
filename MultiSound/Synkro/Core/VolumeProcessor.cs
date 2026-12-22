namespace Synkro.Core;

/// <summary>
/// Volume curve. Linear up to 100%; above that a tanh soft-clipper whose gain for quiet signals
/// equals the volume while full-scale peaks stay at 1.0. The curve is continuous at 100%.
/// </summary>
public readonly record struct GainCurve
{
    private readonly float _drive;  // 0 = linear
    private readonly float _scale;

    /// <param name="volume">User volume, may exceed 1.0.</param>
    /// <param name="gain">Extra linear gain applied afterwards (system volume, mute).</param>
    public GainCurve(float volume, float gain = 1f)
    {
        if (volume <= 1f)
        {
            _drive = 0f;
            _scale = volume * gain;
        }
        else
        {
            _drive = SolveDrive(volume);
            _scale = gain / MathF.Tanh(_drive);
        }
    }

    public float Apply(float x) => _drive == 0f ? x * _scale : MathF.Tanh(x * _drive) * _scale;

    /// <summary>Finds k where k / tanh(k) = volume, i.e. the small-signal gain is the volume.</summary>
    private static float SolveDrive(float volume)
    {
        double lo = 1e-3, hi = volume;
        for (int i = 0; i < 30; i++)
        {
            double mid = (lo + hi) / 2;
            if (mid / Math.Tanh(mid) < volume) lo = mid; else hi = mid;
        }
        return (float)hi;
    }
}

public static class VolumeProcessor
{
    public static void Apply(float[] input, float[] output, int count, float volume)
        => Apply(input, output, count, new GainCurve(volume));

    public static void Apply(float[] input, float[] output, int count, GainCurve curve)
    {
        for (int i = 0; i < count; i++)
            output[i] = curve.Apply(input[i]);
    }

    /// <summary>Glides from one curve to another across the block to avoid zipper noise.</summary>
    public static void ApplyRamp(float[] input, float[] output, int count, GainCurve from, GainCurve to)
    {
        if (from == to)
        {
            Apply(input, output, count, to);
            return;
        }

        float step = 1f / count;
        for (int i = 0; i < count; i++)
        {
            float a = from.Apply(input[i]);
            float b = to.Apply(input[i]);
            output[i] = a + (b - a) * (i * step);
        }
    }
}
