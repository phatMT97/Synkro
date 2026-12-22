using Synkro.Core;
using Xunit;

namespace Synkro.Tests.Core;

public class StreamingResamplerTests
{
    [Theory]
    [InlineData(44100, 48000)]
    [InlineData(48000, 44100)]
    [InlineData(96000, 44100)]
    public void KeepsDurationAndContinuityAcrossBlocks(int inputRate, int outputRate)
    {
        var resampler = new StreamingResampler(inputRate, outputRate, 2);
        var result = new List<float>();
        int frame = 0;

        // One second of a ramp, in uneven blocks
        for (int block = 0; frame < inputRate; block++)
        {
            int frames = Math.Min(400 + block % 7 * 13, inputRate - frame);
            var input = new float[frames * 2];
            for (int i = 0; i < frames; i++, frame++)
            {
                input[i * 2] = (float)frame / inputRate;
                input[i * 2 + 1] = -(float)frame / inputRate;
            }
            int count = resampler.Process(input, input.Length);
            result.AddRange(resampler.Output.Take(count));
        }

        Assert.InRange(result.Count / 2, outputRate - 3, outputRate + 1);
        for (int i = 0; i < result.Count / 2; i++)
        {
            Assert.Equal((float)i / outputRate, result[i * 2], 1e-4f);
            Assert.Equal(-(float)i / outputRate, result[i * 2 + 1], 1e-4f);
        }
    }
}
