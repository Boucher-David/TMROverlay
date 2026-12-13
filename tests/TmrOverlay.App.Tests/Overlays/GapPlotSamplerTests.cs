using System.Drawing;
using TmrOverlay.App.Overlays.GapToLeader;
using Xunit;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class GapPlotSamplerTests
{
    [Fact]
    public void GraphScale_UsesTheCurrentConnectedSegmentWithinTheWindow()
    {
        var points = new (double Time, double Gap, bool StartsSegment)[]
        {
            (100d, 0.2d, true), (115d, 47.34d, false), (207d, 0.8d, true),
            (280d, 1.26d, false), (306d, 1.02d, false), (307d, 52.72d, true)
        };
        var current = GapToLeaderPresentationRules.LatestVisibleSegment(points, 66.7d, 306d,
            point => point.Time, point => point.StartsSegment).ToArray();

        Assert.Equal(new[] { 306d, 280d, 207d }, current.Select(point => point.Time));
        Assert.Equal(1.5d, GapToLeaderPresentationRules.ScaleCeiling(current.Max(point => point.Gap)));
        Assert.Equal(30d, GapToLeaderPresentationRules.ScaleCeiling(26.85d));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void GraphScale_IncludesActiveClassTimingWhenTheFocusGapIsMissing(bool sticky, bool expected)
    {
        Assert.Equal(expected, GapToLeaderPresentationRules.ShouldUseForFocusScale(
            isReference: false, isClassLeader: false, isStale: false, isStickyExit: sticky,
            isCurrentlyDesired: !sticky, deltaSecondsToReference: null, rangeSeconds: 15d));
    }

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
