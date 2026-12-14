using TmrOverlay.App.Performance;
using Xunit;

namespace TmrOverlay.App.Tests.Performance;

public sealed class ProcessCpuSamplerTests
{
    [Fact]
    public void FromDeltas_DistinguishesLogicalProcessorAndAvailableCapacity()
    {
        var now = DateTimeOffset.UnixEpoch;
        var sample = ProcessCpuSample.FromDeltas(now, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3.5), 8);

        Assert.NotNull(sample);
        Assert.Equal(now, sample.TimestampUtc);
        Assert.Equal(2d, sample.SampleWindowSeconds);
        Assert.Equal(175d, sample.PercentOfOneLogicalProcessor);
        Assert.Equal(21.875d, sample.PercentOfAvailableLogicalProcessors);
    }

    [Theory]
    [InlineData(0, 0, 8)]
    [InlineData(2, -1, 8)]
    [InlineData(2, 1, 0)]
    public void FromDeltas_RejectsInvalidCounters(int wallSeconds, int cpuSeconds, int logicalProcessors)
    {
        var sample = ProcessCpuSample.FromDeltas(DateTimeOffset.UnixEpoch, TimeSpan.FromSeconds(wallSeconds),
            TimeSpan.FromSeconds(cpuSeconds), logicalProcessors);

        Assert.Null(sample);
    }
}
