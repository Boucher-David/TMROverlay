using System.Drawing;
using TmrOverlay.App.Overlays.Styling;
using TmrOverlay.Core.TrackMaps;
using static TmrOverlay.App.Overlays.OverlayGeometryContractValues.CanvasOverlays;

namespace TmrOverlay.App.Overlays.TrackMap;

internal sealed record TrackMapPitRejoinRenderModel(
    TrackMapPitRejoinProjection Evidence,
    IReadOnlyList<TrackMapRenderPrimitive> Primitives)
{
    public static TrackMapPitRejoinRenderModel? From(
        TrackMapPitRejoinProjection? projection, Func<double, TrackMapRenderPoint> position)
    {
        if (projection is null || !double.IsFinite(projection.Progress))
        {
            return null;
        }

        var color = OverlayTheme.DesignV2.PitLine;
        var stroke = ColorOf(Color.FromArgb(255, color));
        var border = ColorOf(OverlayTheme.DesignV2.TrackMarkerBorder);
        var primitives = new List<TrackMapRenderPrimitive>();
        if (projection.RangeStartProgress is { } start && projection.RangeEndProgress is { } end
            && double.IsFinite(start) && double.IsFinite(end) && end > start && end - start < 1d)
        {
            var steps = Math.Max(2, (int)Math.Ceiling((end - start) * 192d));
            var points = Enumerable.Range(0, steps + 1)
                .Select(index => position(Normalize(start + (end - start) * index / steps)))
                .ToArray();
            primitives.Add(TrackMapRenderPrimitive.Path(points, Closed: false,
                Stroke: border, StrokeWidth: TrackMapPitRejoinRangeWidth + TrackMapPitRejoinOutlineWidth));
            primitives.Add(TrackMapRenderPrimitive.Path(points, Closed: false,
                Stroke: stroke, StrokeWidth: TrackMapPitRejoinRangeWidth));
        }

        var center = position(Normalize(projection.Progress));
        const double radius = TrackMapPitRejoinDiameter / 2d;
        TrackMapRenderPoint[] diamond =
        [
            new(center.X, center.Y - radius),
            new(center.X + radius, center.Y),
            new(center.X, center.Y + radius),
            new(center.X - radius, center.Y)
        ];
        primitives.Add(TrackMapRenderPrimitive.Path(diamond, Closed: true,
            Stroke: border, StrokeWidth: TrackMapPitRejoinOutlineWidth * 2d));
        primitives.Add(TrackMapRenderPrimitive.Path(diamond, Closed: true,
            Stroke: stroke, StrokeWidth: TrackMapPitRejoinOutlineWidth));
        return new TrackMapPitRejoinRenderModel(projection, primitives);
    }

    private static double Normalize(double progress) => progress - Math.Floor(progress);

    private static TrackMapRenderColor ColorOf(Color color) => new(color.R, color.G, color.B, color.A);
}
