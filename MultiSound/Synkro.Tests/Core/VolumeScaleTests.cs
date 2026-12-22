using Synkro.Core;
using Xunit;

namespace Synkro.Tests.Core;

public class VolumeScaleTests
{
    [Theory]
    [InlineData(0.0, 0f)]
    [InlineData(0.25, 0.5f)]
    [InlineData(0.5, 1f)]
    [InlineData(0.75, 3f)]
    [InlineData(1.0, 5f)]
    public void MapsBothWays(double position, float volume)
    {
        Assert.Equal(volume, VolumeScale.FromSlider(position));
        Assert.Equal(position, VolumeScale.ToSlider(volume), 5);
    }
}
