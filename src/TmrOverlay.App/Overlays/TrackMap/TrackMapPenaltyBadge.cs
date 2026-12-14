using TmrOverlay.Core.Telemetry.Live;
using Geometry = TmrOverlay.App.Overlays.OverlayGeometryContractValues.CanvasOverlays;

namespace TmrOverlay.App.Overlays.TrackMap;

internal sealed record TrackMapPenaltyBadge(
    CarRaceControlPenalty Penalty,
    TrackMapRenderRect Bounds,
    double FontSize,
    TrackMapRenderColor Fill)
{
    public static TrackMapPenaltyBadge BesideMarker(
        CarRaceControlPenalty penalty,
        double x,
        double y,
        double radius)
    {
        var size = Geometry.TrackMapPenaltyBadgeDiameter;
        var fill = penalty.Kind switch
        {
            "repair" => new TrackMapRenderColor(157, 24, 35, 255),
            "warning" => new TrackMapRenderColor(111, 75, 11, 255),
            "disqualified" => new TrackMapRenderColor(83, 41, 136, 255),
            _ => new TrackMapRenderColor(8, 13, 21, 255)
        };
        return new(
            penalty,
            new(x + radius + Geometry.TrackMapPenaltyBadgeGap, y - size, size, size),
            Geometry.TrackMapPenaltyBadgeFontSize,
            fill);
    }
}
