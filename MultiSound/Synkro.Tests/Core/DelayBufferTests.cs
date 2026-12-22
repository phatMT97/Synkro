using Synkro.Core;
using Xunit;

namespace Synkro.Tests.Core;

public class DelayBufferTests
{
    [Fact]
    public void ZeroDelay_PassesThrough()
    {
        var buffer = new DelayBuffer(sampleRate: 48000, channels: 2, delayMs: 0);
        var input = new float[] { 1.0f, 2.0f, 3.0f, 4.0f };
        var output = new float[4];

        buffer.Process(input, output, input.Length);

        Assert.Equal(input, output);
    }

    [Fact]
    public void WithDelay_OutputIsSilentThenDelayed()
    {
        // 1ms delay at 48kHz stereo = 96 samples
        var buffer = new DelayBuffer(sampleRate: 48000, channels: 2, delayMs: 1);
        int delaySamples = 48000 * 2 * 1 / 1000; // 96

        // Send delaySamples worth of 1.0f
        var input1 = new float[delaySamples];
        Array.Fill(input1, 1.0f);
        var output1 = new float[delaySamples];
        buffer.Process(input1, output1, delaySamples);

        // First chunk should be silence (delay buffer initially zero)
        Assert.All(output1, sample => Assert.Equal(0.0f, sample));

        // Send another chunk — should now get the first chunk's data
        var input2 = new float[delaySamples];
        Array.Fill(input2, 2.0f);
        var output2 = new float[delaySamples];
        buffer.Process(input2, output2, delaySamples);

        Assert.All(output2, sample => Assert.Equal(1.0f, sample));
    }

    [Fact]
    public void OddSampleCounts_DoNotSwapChannels()
    {
        // 5 ms at 44.1 kHz stereo is 441 samples, which is not a whole number of frames
        var buffer = new DelayBuffer(sampleRate: 44100, channels: 2, delayMs: 5);
        var data = Stereo(1000, left: 1f, right: -1f);

        buffer.Process(data, data, data.Length);

        Assert.Equal(1f, data[^2]);
        Assert.Equal(-1f, data[^1]);
    }

    [Fact]
    public void UpdateDelay_KeepsPlayingWithoutGap()
    {
        var buffer = new DelayBuffer(sampleRate: 48000, channels: 2, delayMs: 0);
        var data = Stereo(4800, 0.5f, 0.5f);
        buffer.Process(data, new float[data.Length], data.Length);

        buffer.UpdateDelay(50);
        var output = new float[data.Length];
        buffer.Process(data, output, data.Length);

        Assert.All(output, s => Assert.Equal(0.5f, s, 4));
    }

    [Fact]
    public void Clear_DropsOldAudio()
    {
        var buffer = new DelayBuffer(sampleRate: 48000, channels: 2, delayMs: 10);
        var loud = Stereo(480, 1f, 1f);
        buffer.Process(loud, loud, loud.Length);

        buffer.Clear();
        var output = new float[960];
        buffer.Process(new float[960], output, 960);

        Assert.All(output, s => Assert.Equal(0f, s));
    }

    private static float[] Stereo(int frames, float left, float right)
    {
        var data = new float[frames * 2];
        for (int i = 0; i < frames; i++) { data[i * 2] = left; data[i * 2 + 1] = right; }
        return data;
    }
}
