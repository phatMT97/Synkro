using Synkro.Core;
using Xunit;

namespace Synkro.Tests.Core;

public class DelayCalculatorTests
{
    [Fact]
    public void NoOutputs_ReturnsEmpty() => Assert.Empty(DelayCalculator.Compute([]));

    [Fact]
    public void WiredWaitsForBluetooth()
        => Assert.Equal(new[] { 170, 0 }, DelayCalculator.Compute([new(10, 0), new(180, 0)]));

    [Fact]
    public void OutputsWaitForSlowSource()
        => Assert.Equal(new[] { 170 }, DelayCalculator.Compute([new(10, 0)], sourceLatencyMs: 180));

    [Fact]
    public void NegativeFineTuneOnSlowestDevice_DelaysTheOthers()
        => Assert.Equal(new[] { 200, 0 }, DelayCalculator.Compute([new(10, 0), new(180, -30)]));
}
