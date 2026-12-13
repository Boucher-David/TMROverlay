using System.Drawing;
using TmrOverlay.App.Overlays.GapToLeader;
using Xunit;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class GapPlotSamplerTests
{
    [Fact]
    public void DenseTraceKeepsExtremaLapEdgesAndSegmentsWithinPlotResolution()
    {
        var points = Enumerable.Range(0, 18_000).Select(index => new GapPlotPoint(
            new PointF(index / 90f, index == 681 ? 200 : index == 684 ? -150 : index % 90),
            StartsSegment: index == 9_505,
            LapBoundary: index == 13_428)).ToArray();

        var visible = GapPlotSampler.Select(points);

        Assert.Equal(points[0], visible[0]);
        Assert.Equal(points[^1], visible[^1]);
        foreach (var index in new[] { 681, 684, 9504, 9505, 13427, 13428 })
        {
            Assert.Contains(points[index], visible);
        }
        Assert.InRange(visible.Count, 200, 408);
        Assert.Equal(visible.OrderBy(point => point.Position.X), visible);
        Assert.Equal(18_000, points.Length);
    }
}
