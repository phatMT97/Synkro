using Xunit;
using Synkro.Core;

namespace Synkro.Tests.Core;

public class VolumeProcessorTests
{
    [Fact]
    public void FullVolume_NoChange()
    {
        var input = new float[] { 0.5f, -0.5f, 1.0f, -1.0f };
        var output = new float[4];

        VolumeProcessor.Apply(input, output, 4, volume: 1.0f);

        Assert.Equal(input, output);
    }

    [Fact]
    public void HalfVolume_HalvesSamples()
    {
        var input = new float[] { 1.0f, -1.0f, 0.6f, -0.4f };
        var output = new float[4];

        VolumeProcessor.Apply(input, output, 4, volume: 0.5f);

        Assert.Equal(new float[] { 0.5f, -0.5f, 0.3f, -0.2f }, output);
    }

    [Fact]
    public void ZeroVolume_AllSilence()
    {
        var input = new float[] { 1.0f, -1.0f, 0.5f };
        var output = new float[3];

        VolumeProcessor.Apply(input, output, 3, volume: 0.0f);

        Assert.All(output, s => Assert.Equal(0.0f, s));
    }

    [Fact]
    public void Boost_IsContinuousAt100Percent()
    {
        Assert.Equal(new GainCurve(1f).Apply(0.1f), new GainCurve(1.01f).Apply(0.1f), 0.002f);
    }

    [Theory]
    [InlineData(1.5f)]
    [InlineData(3f)]
    [InlineData(5f)]
    public void Boost_AmplifiesQuietSignalsAndKeepsPeaksInRange(float volume)
    {
        var curve = new GainCurve(volume);

        Assert.Equal(0.001f * volume, curve.Apply(0.001f), 0.0001f);
        Assert.Equal(1f, curve.Apply(1f), 0.0001f);
    }

    [Fact]
    public void Ramp_MovesGraduallyBetweenVolumes()
    {
        var input = Enumerable.Repeat(1f, 100).ToArray();
        var output = new float[100];

        VolumeProcessor.ApplyRamp(input, output, 100, new GainCurve(0f), new GainCurve(1f));

        Assert.Equal(0f, output[0]);
        for (int i = 1; i < 100; i++)
            Assert.InRange(output[i] - output[i - 1], 0.005f, 0.015f);
    }
}
