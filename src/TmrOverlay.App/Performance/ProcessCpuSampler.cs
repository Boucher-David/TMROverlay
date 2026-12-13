using System.ComponentModel;
using System.Diagnostics;

namespace TmrOverlay.App.Performance;

internal sealed class ProcessCpuSampler
{
    private static readonly TimeSpan MinimumSampleWindow = TimeSpan.FromSeconds(1);
    private (long Timestamp, TimeSpan ProcessorTime)? _previous;

    public ProcessCpuSample? TrySample(Process process)
    {
        var timestamp = Stopwatch.GetTimestamp();
        if (_previous is { } baseline && Stopwatch.GetElapsedTime(baseline.Timestamp, timestamp) < MinimumSampleWindow)
        {
            return null;
        }

        TimeSpan processorTime;
        try
        {
            processorTime = process.TotalProcessorTime;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return null;
        }

        var previous = _previous;
        _previous = (timestamp, processorTime);
        return previous is { } sample
            ? ProcessCpuSample.FromDeltas(DateTimeOffset.UtcNow, Stopwatch.GetElapsedTime(sample.Timestamp, timestamp),
                processorTime - sample.ProcessorTime, Environment.ProcessorCount)
            : null;
    }
}

internal sealed record ProcessCpuSample(
    DateTimeOffset TimestampUtc,
    double SampleWindowSeconds,
    double PercentOfOneLogicalProcessor,
    double PercentOfAvailableLogicalProcessors)
{
    public static ProcessCpuSample? FromDeltas(DateTimeOffset timestampUtc, TimeSpan elapsed, TimeSpan processorTime, int logicalProcessors)
    {
        if (elapsed <= TimeSpan.Zero || processorTime < TimeSpan.Zero || logicalProcessors <= 0)
        {
            return null;
        }

        var percentOfOne = 100d * processorTime.Ticks / elapsed.Ticks;
        return new ProcessCpuSample(timestampUtc, elapsed.TotalSeconds, percentOfOne, percentOfOne / logicalProcessors);
    }
}
