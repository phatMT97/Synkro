namespace Synkro.Core;

/// <summary>
/// Delay line for interleaved audio. The ring keeps its history when the delay changes and
/// cross-fades between the old and new read position, so tuning by ear while music is playing
/// does not produce gaps or clicks.
/// <see cref="Process"/> must be called from one thread at a time; <see cref="UpdateDelay"/>
/// may be called from any thread.
/// </summary>
public class DelayBuffer
{
    public const int MaxDelayMs = 1000;
    private const int FadeMs = 10;

    private readonly float[] _ring;
    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly int _fadeFrames;
    private int _writePos;
    private int _currentDelay;          // samples, always a whole number of frames
    private volatile int _targetDelay;  // samples, picked up at the next Process call

    public DelayBuffer(int sampleRate, int channels, int delayMs)
    {
        _sampleRate = sampleRate;
        _channels = channels;
        _fadeFrames = Math.Max(1, sampleRate * FadeMs / 1000);
        _ring = new float[MsToSamples(MaxDelayMs) + channels];
        _currentDelay = _targetDelay = MsToSamples(delayMs);
    }

    /// <summary>Input and output may be the same array.</summary>
    public void Process(float[] input, float[] output, int count)
    {
        int oldDelay = _currentDelay;
        int newDelay = _targetDelay;
        int fadeFrames = oldDelay == newDelay ? 0 : Math.Min(_fadeFrames, count / _channels);

        for (int i = 0; i < count; i++)
        {
            _ring[_writePos] = input[i];
            float sample = ReadBehind(newDelay);

            int frame = i / _channels;
            if (frame < fadeFrames)
            {
                float t = (float)frame / fadeFrames;
                sample = ReadBehind(oldDelay) * (1f - t) + sample * t;
            }

            output[i] = sample;
            if (++_writePos == _ring.Length) _writePos = 0;
        }

        if (count > 0) _currentDelay = newDelay;
    }

    public void UpdateDelay(int delayMs) => _targetDelay = MsToSamples(delayMs);

    /// <summary>Drops the history. Call from the processing thread.</summary>
    public void Clear() => Array.Clear(_ring);

    private float ReadBehind(int delay)
    {
        int pos = _writePos - delay;
        if (pos < 0) pos += _ring.Length;
        return _ring[pos];
    }

    /// <summary>
    /// Rounds to whole frames. Rounding to samples instead would swap left and right whenever
    /// the result is odd (e.g. 5 ms at 44.1 kHz stereo = 441 samples).
    /// </summary>
    private int MsToSamples(int ms)
        => _sampleRate * Math.Clamp(ms, 0, MaxDelayMs) / 1000 * _channels;
}
