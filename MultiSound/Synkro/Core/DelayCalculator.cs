namespace Synkro.Core;

public readonly record struct OutputTiming(int LatencyMs, int FineTuneMs);

public static class DelayCalculator
{
    /// <summary>
    /// Computes the delay for each output so that all of them line up with the slowest one,
    /// then applies the per-device fine-tune.
    /// A negative fine-tune on the slowest device cannot make it play earlier, so in that case
    /// every other output is pushed back by the same amount instead.
    /// </summary>
    /// <param name="sourceLatencyMs">Latency of the capture source, which also plays natively.</param>
    public static int[] Compute(IReadOnlyList<OutputTiming> outputs, int sourceLatencyMs = 0)
    {
        if (outputs.Count == 0) return Array.Empty<int>();

        int slowest = Math.Max(sourceLatencyMs, outputs.Max(o => o.LatencyMs));
        var delays = outputs.Select(o => slowest - o.LatencyMs + o.FineTuneMs).ToArray();

        int shift = Math.Max(0, -delays.Min());
        for (int i = 0; i < delays.Length; i++)
            delays[i] += shift;

        return delays;
    }
}
