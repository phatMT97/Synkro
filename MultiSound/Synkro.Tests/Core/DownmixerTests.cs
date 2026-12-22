using Synkro.Core;
using Xunit;

namespace Synkro.Tests.Core;

public class DownmixerTests
{
    [Fact]
    public void Surround_KeepsCentreChannel()
    {
        var output = new float[2];
        int count = Downmixer.ToStereo([0f, 0f, 1f, 0f, 0f, 0f], 6, 6, output);

        Assert.Equal(2, count);
        Assert.Equal(0.7071f, output[0], 0.001f);
        Assert.Equal(0.7071f, output[1], 0.001f);
    }

    [Fact]
    public void SixteenChannels_UsesFirstTwoOnly()
    {
        var input = Enumerable.Repeat(1f, 16).ToArray();
        input[0] = 0.2f;
        input[1] = 0.3f;
        var output = new float[2];

        Downmixer.ToStereo(input, 16, 16, output);

        Assert.Equal(new[] { 0.2f, 0.3f }, output);
    }
}
