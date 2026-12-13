using System.Drawing;

namespace TmrOverlay.App.Overlays.GapToLeader;

internal readonly record struct GapPlotPoint(PointF Position, bool StartsSegment, bool LapBoundary);

internal static class GapPlotSampler
{
    // Keep the vertical envelope in each screen column and the exact topology of
    // the line. The original time series remains available to timing calculations.
    public static IReadOnlyList<GapPlotPoint> Select(IReadOnlyList<GapPlotPoint> points)
    {
        if (points.Count <= 2)
        {
            return points;
        }

        var keep = new bool[points.Count];
        keep[0] = true;
        keep[^1] = true;
        var minimum = 0;
        var maximum = 0;
        var column = MathF.Floor(points[0].Position.X);
        for (var index = 1; index < points.Count; index++)
        {
            var point = points[index];
            var nextColumn = MathF.Floor(point.Position.X);
            if (point.StartsSegment || nextColumn != column)
            {
                keep[minimum] = keep[maximum] = true;
                minimum = maximum = index;
                column = nextColumn;
            }

            if (point.StartsSegment || point.LapBoundary)
            {
                keep[index - 1] = keep[index] = true;
            }

            if (point.Position.Y < points[minimum].Position.Y)
            {
                minimum = index;
            }

            if (point.Position.Y > points[maximum].Position.Y)
            {
                maximum = index;
            }
        }

        keep[minimum] = keep[maximum] = true;
        var selected = new List<GapPlotPoint>();
        for (var index = 0; index < points.Count; index++)
        {
            if (keep[index])
            {
                selected.Add(points[index]);
            }
        }

        return selected;
    }
}
