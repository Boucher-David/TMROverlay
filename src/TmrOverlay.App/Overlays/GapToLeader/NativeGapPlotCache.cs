using System.Drawing;
using System.Drawing.Drawing2D;
using TmrOverlay.App.Overlays.DesignV2;

namespace TmrOverlay.App.Overlays.GapToLeader;

internal sealed class NativeGapPlotCache : IDisposable
{
    private readonly Dictionary<int, NativeGapPath> _paths = [];
    private DesignV2GraphBody? _graph;
    private RectangleF _plot;

    public NativeGapPath Get(DesignV2GraphBody graph, DesignV2GapSeries series, RectangleF plot, double maximumGap)
    {
        if (!ReferenceEquals(_graph, graph) || _plot != plot)
        {
            DisposePaths();
            _graph = graph;
            _plot = plot;
        }

        if (_paths.TryGetValue(series.CarIdx, out var cached))
        {
            return cached;
        }

        var points = new List<GapPlotPoint>(series.Points.Count);
        var beginsVisibleSegment = true;
        PointF? endpoint = null;
        for (var index = 0; index < series.Points.Count; index++)
        {
            var point = series.Points[index];
            if (!DesignV2LiveOverlayForm.GapPointInScale(point, graph, maximumGap))
            {
                beginsVisibleSegment = true;
                endpoint = null;
                continue;
            }

            var position = DesignV2LiveOverlayForm.GapGraphPoint(point, graph, plot, maximumGap);
            points.Add(new GapPlotPoint(position, point.StartsSegment || beginsVisibleSegment,
                index > 0 && point.CompletedLap != series.Points[index - 1].CompletedLap));
            beginsVisibleSegment = false;
            endpoint = position;
        }

        var path = new GraphicsPath();
        var segment = new List<PointF>();
        foreach (var point in GapPlotSampler.Select(points))
        {
            if (point.StartsSegment)
            {
                AppendSegment(path, segment);
                segment.Clear();
            }

            segment.Add(point.Position);
        }

        AppendSegment(path, segment);
        var prepared = new NativeGapPath(path, endpoint);
        _paths.Add(series.CarIdx, prepared);
        return prepared;
    }

    private static void AppendSegment(GraphicsPath path, List<PointF> segment)
    {
        if (segment.Count == 0)
        {
            return;
        }

        path.StartFigure();
        if (segment.Count == 1)
        {
            path.AddLine(segment[0], segment[0]);
        }
        else
        {
            path.AddLines(segment.ToArray());
        }
    }

    public void Dispose()
    {
        DisposePaths();
        _graph = null;
    }

    private void DisposePaths()
    {
        foreach (var prepared in _paths.Values)
        {
            prepared.Path.Dispose();
        }

        _paths.Clear();
    }
}

internal sealed record NativeGapPath(GraphicsPath Path, PointF? Endpoint);
