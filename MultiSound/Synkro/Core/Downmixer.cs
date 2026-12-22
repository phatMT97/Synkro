namespace Synkro.Core;

public static class Downmixer
{
    private const float Minus3Db = 0.7071f;

    /// <summary>
    /// Folds a multichannel capture to stereo. 5.1 and 7.1 sources mix the centre and surround
    /// channels in, otherwise film dialogue would disappear. Other layouts (such as the 16-channel
    /// VB-Audio cable) are not speaker layouts, so only channels 1 and 2 are used.
    /// </summary>
    /// <returns>Number of samples written to <paramref name="output"/>.</returns>
    public static int ToStereo(float[] input, int count, int channels, float[] output)
    {
        int frames = count / channels;
        bool surround = channels is 6 or 8;

        for (int f = 0; f < frames; f++)
        {
            int src = f * channels;
            float left = input[src];
            float right = input[src + 1];

            if (surround)
            {
                // FL FR FC LFE BL BR [SL SR]
                float centre = input[src + 2] * Minus3Db;
                left += centre + input[src + 4] * Minus3Db;
                right += centre + input[src + 5] * Minus3Db;
                if (channels == 8)
                {
                    left += input[src + 6] * Minus3Db;
                    right += input[src + 7] * Minus3Db;
                }
            }

            output[f * 2] = left;
            output[f * 2 + 1] = right;
        }

        return frames * 2;
    }
}
