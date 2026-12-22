namespace Synkro.Core;

/// <summary>
/// Linear-interpolation resampler for interleaved audio. It carries the fractional position and
/// the last frame across blocks, so block boundaries stay continuous and no time is lost to rounding.
/// </summary>
public class StreamingResampler
{
    private readonly int _channels;
    private readonly double _step;     // input frames per output frame
    private readonly float[] _last;    // final frame of the previous block (index -1)
    private double _pos;
    private float[] _output = Array.Empty<float>();

    public StreamingResampler(int inputRate, int outputRate, int channels)
    {
        _channels = channels;
        _step = (double)inputRate / outputRate;
        _last = new float[channels];
    }

    /// <summary>Result of the last <see cref="Process"/> call; reused between calls.</summary>
    public float[] Output => _output;

    /// <returns>Number of samples written to <see cref="Output"/>.</returns>
    public int Process(float[] input, int count)
    {
        int frames = count / _channels;
        if (frames == 0) return 0;

        int needed = ((int)((frames + 1) / _step) + 2) * _channels;
        if (_output.Length < needed) _output = new float[needed];

        int written = 0;
        while (_pos < frames - 1)
        {
            int idx = (int)Math.Floor(_pos);
            float frac = (float)(_pos - idx);
            for (int ch = 0; ch < _channels; ch++)
            {
                float a = idx < 0 ? _last[ch] : input[idx * _channels + ch];
                float b = input[(idx + 1) * _channels + ch];
                _output[written++] = a + (b - a) * frac;
            }
            _pos += _step;
        }

        _pos -= frames;
        Array.Copy(input, (frames - 1) * _channels, _last, 0, _channels);
        return written;
    }
}
