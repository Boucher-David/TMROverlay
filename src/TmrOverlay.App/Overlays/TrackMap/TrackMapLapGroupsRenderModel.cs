using TmrOverlay.Core.Telemetry.Live;
using Geometry = TmrOverlay.App.Overlays.OverlayGeometryContractValues.TrackMapLapGroups;

namespace TmrOverlay.App.Overlays.TrackMap;

internal static class TrackMapLapGroupsRenderModel
{
    private const double Width = TrackMapRenderModel.DesignWidth;
    private const double Height = TrackMapRenderModel.DesignHeight;
    private const double MidX = Width / 2d;
    private static readonly double[] LapTicks = [0d, 0.25d, 0.5d, 0.75d, 1d];
    private static readonly TrackMapRenderColor AxisColor = new(149, 176, 202, 220);
    private static readonly TrackMapRenderColor LabelColor = new(239, 245, 253, 255);
    private static readonly TrackMapRenderColor PitTextColor = new(165, 220, 216, 255);
    private static readonly TrackMapRenderColor PitBackground = new(18, 35, 49, 210);
    private static readonly TrackMapRenderColor MarkerStroke = new(8, 15, 23, 255);

    public static TrackMapRenderModel Build(TrackMapOverlayViewModel view)
    {
        var rings = view.Mode == TrackMapModes.Rings;
        var model = new TrackMapRenderModel(Width, Height, view.IsAvailable, rings ? "rings" : "rows", [], []);
        if (!view.IsAvailable || view.LapGroups is not { } groups)
        {
            return model;
        }

        List<TrackMapRenderLabel> labels = [];
        List<TrackMapRenderPrimitive> primitives = [];
        List<TrackMapRenderMarker> markers = [];
        var classLabel = groups.ClassName;
        var referenceLabel = groups.ClassLeaderCarNumber is { Length: > 0 } leader
            ? $"{classLabel ?? "Class"} · Class leader #{leader}"
            : groups.ClassLeaderCarIdx is not null ? $"{classLabel ?? "Class"} · Class leader" : classLabel;
        if (!string.IsNullOrWhiteSpace(referenceLabel))
        {
            labels.Add(Centered(referenceLabel, MidX, rings ? Geometry.RingReferenceY : Geometry.RowReferenceY, Width - 40d));
        }

        if (groups.State == LiveTrackMapLapGroups.Ready)
        {
            AddLapGroup(0, groups.IsRace ? "Lead lap" : "On track", rings, groups, primitives, markers, labels);
            if (groups.Cars?.Any(car => car.LapsDown == 1) == true)
            {
                AddLapGroup(1, "1 lap down", rings, groups, primitives, markers, labels);
            }
        }
        else
        {
            var waitingText = groups.State switch
            {
                LiveTrackMapLapGroups.WaitingForFocus => "Waiting for focus",
                LiveTrackMapLapGroups.WaitingForSession => "Waiting for session",
                _ => "Waiting for lap groups"
            };
            labels.Add(Centered(waitingText, MidX, rings ? Geometry.RingCenterY - 35d : Geometry.LeadRowY, Width - 40d));
        }

        if (groups.Cars is not null || groups.ClassName is not null || groups.PitRoadCount > 0)
        {
            AddPitStrip(groups, rings, primitives, labels);
        }

        if (groups.TwoOrMoreLapsDownCount > 0)
        {
            var focus = groups.FocusTwoOrMoreLapsDown ? $" · {FocusLabel(groups.FocusCarNumber)}" : string.Empty;
            labels.Add(Centered($"2+ laps down · {CarCount(groups.TwoOrMoreLapsDownCount)}{focus}", MidX,
                rings ? Geometry.RingSummaryY : Geometry.RowSummaryY, Width - 40d));
        }

        return model with { Primitives = primitives, Markers = markers, Labels = labels };
    }

    private static void AddLapGroup(
        int lap,
        string text,
        bool rings,
        LiveTrackMapLapGroups groups,
        List<TrackMapRenderPrimitive> primitives,
        List<TrackMapRenderMarker> markers,
        List<TrackMapRenderLabel> labels)
    {
        var rowY = lap == 0 ? Geometry.LeadRowY : Geometry.LappedRowY;
        var radius = lap == 0 ? Geometry.OuterRadius : Geometry.InnerRadius;
        if (rings)
        {
            primitives.Add(TrackMapRenderPrimitive.Arc(
                new TrackMapRenderRect(Geometry.RingCenterX - radius, Geometry.RingCenterY - radius, radius * 2d, radius * 2d),
                Geometry.RingStartDegrees, Geometry.RingSweepDegrees, AxisColor, 2d));
            labels.Add(Centered(text, lap == 0 ? MidX - 72d : MidX + 72d, Geometry.RingLegendY, 106d));
        }
        else
        {
            primitives.Add(TrackMapRenderPrimitive.Line(Position(0d), Position(1d), AxisColor, 2d));
            labels.Add(new TrackMapRenderLabel(
                text, new TrackMapRenderRect(20d, rowY - Geometry.LabelHeight / 2d, Geometry.RowLeft - 29d, Geometry.LabelHeight),
                Geometry.LabelFontSize, true, "left", LabelColor));
        }

        foreach (var tick in LapTicks)
        {
            var isSeam = tick is 0d or 1d;
            var length = isSeam ? Geometry.StartFinishTickRadius : Geometry.DistanceTickRadius;
            var point = Position(tick);
            var start = rings ? RingPoint(tick, radius - length) : point with { Y = rowY - length };
            var end = rings ? RingPoint(tick, radius + length) : point with { Y = rowY + length };
            primitives.Add(TrackMapRenderPrimitive.Line(start, end, AxisColor, isSeam ? 2d : 1d));
            if (lap == 0 && isSeam)
            {
                labels.Add(Centered("S/F", point.X, point.Y + (rings ? 23d : -25d), 36d, detail: true));
            }
        }

        AddMarkers(groups.Cars ?? [], lap, Position, markers, labels);

        TrackMapRenderPoint Position(double pct) => rings
            ? RingPoint(pct, radius)
            : new TrackMapRenderPoint(Geometry.RowLeft + (Geometry.RowRight - Geometry.RowLeft) * pct, rowY);
    }

    private static void AddMarkers(
        IReadOnlyList<LiveTrackMapLapCar> cars,
        int lap,
        Func<double, TrackMapRenderPoint> position,
        List<TrackMapRenderMarker> markers,
        List<TrackMapRenderLabel> labels)
    {
        List<MarkerCluster> clusters = [];
        foreach (var car in cars.Where(car => car.LapsDown == lap)
                     .OrderByDescending(car => car.IsFocus).ThenByDescending(car => car.IsClassLeader).ThenBy(car => car.CarIdx))
        {
            var point = position(car.LapDistPct);
            var nearby = clusters.FirstOrDefault(cluster => Overlaps(point, cluster.Point));
            if (nearby is not null && !car.IsFocus && !car.IsClassLeader)
            {
                nearby.HiddenCount++;
            }
            else
            {
                clusters.Add(new MarkerCluster(car, point));
            }
        }

        foreach (var cluster in clusters.AsEnumerable().Reverse())
        {
            var car = cluster.Car;
            var point = cluster.Point;
            markers.Add(new TrackMapRenderMarker(
                car.CarIdx, point.X, point.Y, car.IsFocus ? Geometry.FocusRadius : car.IsClassLeader ? Geometry.LeaderRadius : Geometry.CarRadius,
                IsFocus: car.IsFocus, IsPlayerFocus: false,
                Fill: TrackMapRenderModel.MarkerColor(car.ClassColorHex, car.IsFocus, false, TrackMapMarkerAlertKind.None),
                Stroke: car.IsFocus || car.IsClassLeader ? LabelColor : MarkerStroke,
                StrokeWidth: car.IsFocus ? 2.4d : 1.3d, Label: null, LabelColor: LabelColor, LabelFontSize: Geometry.DetailFontSize));

            if ((car.IsFocus || car.IsClassLeader) && car.CarNumber is { Length: > 0 } carNumber)
            {
                labels.Add(Centered($"#{carNumber}", point.X, point.Y + (car.IsFocus ? 19d : -17d), 46d, detail: true));
            }
            if (cluster.HiddenCount > 0)
            {
                labels.Add(Centered($"+{cluster.HiddenCount}", point.X, point.Y + (car.IsFocus ? -15d : 16d), 32d, detail: true));
            }
        }
    }

    private static bool Overlaps(TrackMapRenderPoint a, TrackMapRenderPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return dx * dx + dy * dy <= Geometry.GroupOverlapDistance * Geometry.GroupOverlapDistance;
    }

    private static TrackMapRenderPoint RingPoint(double pct, double radius)
    {
        var radians = (Geometry.RingStartDegrees + Geometry.RingSweepDegrees * pct) * Math.PI / 180d;
        return new TrackMapRenderPoint(
            Geometry.RingCenterX + radius * Math.Cos(radians),
            Geometry.RingCenterY + radius * Math.Sin(radians));
    }

    private static void AddPitStrip(LiveTrackMapLapGroups groups, bool rings, List<TrackMapRenderPrimitive> primitives, List<TrackMapRenderLabel> labels)
    {
        var width = rings ? Geometry.RingPitStripWidth : Geometry.RowPitStripWidth;
        var y = rings ? Geometry.RingCenterY : Geometry.RowPitStripY;
        var left = MidX - width / 2d;
        var right = MidX + width / 2d;
        var top = y - Geometry.PitStripHeight / 2d;
        var bottom = y + Geometry.PitStripHeight / 2d;
        primitives.Add(TrackMapRenderPrimitive.Path(
            [new(left, top), new(right, top), new(right, bottom), new(left, bottom)], Closed: true, Fill: PitBackground));
        var pitStatus = groups.HasPitRoadEvidence ? CarCount(groups.PitRoadCount) : "Waiting";
        labels.Add(Centered($"Pit road · {pitStatus}", MidX, y, width, color: PitTextColor));
        if (groups.FocusOnPitRoad)
        {
            labels.Add(Centered(FocusLabel(groups.FocusCarNumber), MidX, y + Geometry.PitStripHeight, width,
                detail: true, color: PitTextColor));
        }
    }

    private static TrackMapRenderLabel Centered(string text, double x, double y, double width, bool detail = false, TrackMapRenderColor? color = null)
    {
        var rect = new TrackMapRenderRect(x - width / 2d, y - Geometry.LabelHeight / 2d, width, Geometry.LabelHeight);
        return new TrackMapRenderLabel(text, rect, detail ? Geometry.DetailFontSize : Geometry.LabelFontSize, !detail, "center", color ?? LabelColor);
    }

    private static string CarCount(int count) => count == 1 ? "1 car" : $"{count} cars";

    private static string FocusLabel(string? carNumber) => carNumber is { Length: > 0 } ? $"Focus #{carNumber}" : "Focus car";

    private sealed record MarkerCluster(LiveTrackMapLapCar Car, TrackMapRenderPoint Point)
    {
        public int HiddenCount { get; set; }
    }
}
