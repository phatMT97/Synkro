namespace Synkro.Core;

/// <summary>
/// Maps slider travel (0..1) to volume. The left half covers 0-100% and the right half the
/// 100-500% boost range, so everyday volumes are not squeezed into a fifth of the slider.
/// </summary>
public static class VolumeScale
{
    public const float MaxVolume = 5.0f;

    public static float FromSlider(double position)
    {
        position = Math.Clamp(position, 0, 1);
        double volume = position <= 0.5
            ? position * 2
            : 1 + (position - 0.5) * 2 * (MaxVolume - 1);
        return (float)Math.Round(volume, 2);
    }

    public static double ToSlider(float volume)
        => volume <= 1f ? volume / 2.0 : 0.5 + (volume - 1.0) / (MaxVolume - 1) / 2;
}
