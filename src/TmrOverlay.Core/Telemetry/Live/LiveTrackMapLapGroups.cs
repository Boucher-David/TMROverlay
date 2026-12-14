using TmrOverlay.Core.Overlays;

namespace TmrOverlay.Core.Telemetry.Live;

internal sealed record LiveTrackMapLapGroups(
    string State,
    bool IsRace,
    int? FocusCarIdx = null,
    int? ClassLeaderCarIdx = null,
    string? ClassName = null,
    string? ClassLeaderCarNumber = null,
    IReadOnlyList<LiveTrackMapLapCar>? Cars = null,
    int PitRoadCount = 0,
    int TwoOrMoreLapsDownCount = 0,
    int MissingPlacementCount = 0,
    string? FocusCarNumber = null,
    bool FocusOnPitRoad = false,
    bool FocusTwoOrMoreLapsDown = false,
    bool HasPitRoadEvidence = false)
{
    public const string Ready = "ready";
    public const string WaitingForFocus = "waiting_for_focus";
    public const string WaitingForClassLeader = "waiting_for_class_leader";
    public const string WaitingForSession = "waiting_for_session";

    // Near an integer separation, a rounding error or a transient mismatch can change laps-down.
    private const double LapBoundaryMargin = 0.005d;

    public static LiveTrackMapLapGroups From(LiveRaceModels models, OverlaySessionKind? sessionKind)
    {
        var isRace = sessionKind == OverlaySessionKind.Race;
        if (sessionKind is null)
        {
            return new LiveTrackMapLapGroups(WaitingForSession, IsRace: false);
        }

        var timing = models.Timing;
        var focusCarIdx = models.Reference.FocusCarIdx;
        var focusClass = models.Reference.ReferenceCarClass;
        if (focusCarIdx is not { } focusIdx || focusClass is not { } classId)
        {
            return new LiveTrackMapLapGroups(WaitingForFocus, isRace, focusCarIdx);
        }

        var scoringRows = models.Scoring.Rows
            .Where(row => row.CarClass == classId)
            .GroupBy(row => row.CarIdx)
            .ToDictionary(group => group.Key, group => group.First());
        var classGroup = models.Scoring.ClassGroups.FirstOrDefault(group => group.CarClass == classId);
        var classRows = timing.OverallRows.Where(row => row.CarClass == classId || scoringRows.ContainsKey(row.CarIdx)).ToArray();
        var focus = classRows.FirstOrDefault(row => row.CarIdx == focusIdx);
        var className = classGroup?.ClassName ?? focus?.CarClassName;
        var focusCarNumber = focus is null ? null : CarNumber(focus, scoringRows);
        var focusOnPitRoad = focus is not null && IsOnPitRoad(focus);
        var leader = isRace ? ClassLeader(timing, scoringRows, classRows) : null;
        var leaderProgress = leader is null ? null : RaceProgress(leader, models.TrackMap.UnsettledRaceProgressCars);
        var leaderNumber = leader is null ? null : CarNumber(leader, scoringRows);
        var pitRoadCount = classRows.Count(IsOnPitRoad);
        var hasPitRoadEvidence = classRows.Any(row => row.TrackSurface is not < 0 && row.OnPitRoad is not null);
        if (isRace && leaderProgress is null)
        {
            return new LiveTrackMapLapGroups(
                WaitingForClassLeader, true, focusIdx, leader?.CarIdx, className, leaderNumber,
                PitRoadCount: pitRoadCount, MissingPlacementCount: classRows.Count(CanPlotOnTrack),
                FocusCarNumber: focusCarNumber, FocusOnPitRoad: focusOnPitRoad, HasPitRoadEvidence: hasPitRoadEvidence);
        }

        List<LiveTrackMapLapCar> cars = [];
        var missing = 0;
        var twoOrMoreLapsDown = 0;
        var focusTwoOrMoreLapsDown = false;
        foreach (var row in classRows)
        {
            if (!CanPlotOnTrack(row))
            {
                if (row.TrackSurface is 0 or 3 && !IsOnPitRoad(row))
                {
                    missing++;
                }
                continue;
            }

            var isFocus = row.CarIdx == focusIdx;
            var isLeader = row.CarIdx == leader?.CarIdx;
            if (isRace && !row.HasTakenGrid && !isFocus && !isLeader)
            {
                continue;
            }

            var group = isRace ? LapGroup(row, leaderProgress!.Value, models.TrackMap.UnsettledRaceProgressCars) : 0;
            if (group is null)
            {
                missing++;
                continue;
            }

            if (group >= 2)
            {
                twoOrMoreLapsDown++;
                focusTwoOrMoreLapsDown |= isFocus;
                continue;
            }

            scoringRows.TryGetValue(row.CarIdx, out var scoring);
            cars.Add(new LiveTrackMapLapCar(
                row.CarIdx, row.LapDistPct!.Value, group.Value, isFocus, isLeader,
                CarNumber(row, scoringRows), scoring?.CarClassColorHex ?? row.CarClassColorHex));
        }

        return new LiveTrackMapLapGroups(
            Ready, isRace, focusIdx, leader?.CarIdx, className, leaderNumber,
            cars, pitRoadCount, twoOrMoreLapsDown, missing, focusCarNumber, focusOnPitRoad, focusTwoOrMoreLapsDown, hasPitRoadEvidence);
    }

    private static LiveTimingRow? ClassLeader(
        LiveTimingModel timing,
        IReadOnlyDictionary<int, LiveScoringRow> scoringRows,
        IReadOnlyList<LiveTimingRow> classRows)
    {
        var scoredLeaders = scoringRows.Values.Where(row => row.ClassPosition == 1).Take(2).ToArray();
        return scoredLeaders.Length switch
        {
            1 => classRows.FirstOrDefault(row => row.CarIdx == scoredLeaders[0].CarIdx),
            0 => classRows.FirstOrDefault(row => row.CarIdx == timing.ClassLeaderCarIdx && row.ClassPosition == 1),
            _ => null
        };
    }

    private static bool IsOnPitRoad(LiveTimingRow row) => row.OnPitRoad == true && row.TrackSurface is not < 0;

    private static bool CanPlotOnTrack(LiveTimingRow row)
    {
        return row.HasSpatialProgress && row.LapDistPct is >= 0d and <= 1d
            && row.OnPitRoad != true && (row.TrackSurface is 0 or 3 || row.TrackSurface is null && row.OnPitRoad == false);
    }

    private static double? RaceProgress(LiveTimingRow row, IReadOnlySet<int>? unsettled)
    {
        return unsettled?.Contains(row.CarIdx) != true && row.HasSpatialProgress
            && row.TrackSurface is not < 0 && row.LapCompleted is >= 0 && row.LapDistPct is >= 0d and <= 1d
            ? row.LapCompleted.Value + row.LapDistPct.Value
            : null;
    }

    private static int? LapGroup(LiveTimingRow row, double leaderProgress, IReadOnlySet<int>? unsettled)
    {
        if (RaceProgress(row, unsettled) is not { } progress)
        {
            return null;
        }

        var deficit = leaderProgress - progress;
        if (deficit <= -1d + LapBoundaryMargin
            || Math.Abs(deficit - 1d) <= LapBoundaryMargin
            || Math.Abs(deficit - 2d) <= LapBoundaryMargin)
        {
            return null;
        }

        return deficit >= 2d ? 2 : deficit >= 1d ? 1 : 0;
    }

    private static string? CarNumber(LiveTimingRow row, IReadOnlyDictionary<int, LiveScoringRow> scoringRows)
    {
        return scoringRows.TryGetValue(row.CarIdx, out var scored) ? scored.CarNumber ?? row.CarNumber : row.CarNumber;
    }
}

internal sealed record LiveTrackMapLapCar(
    int CarIdx,
    double LapDistPct,
    int LapsDown,
    bool IsFocus,
    bool IsClassLeader,
    string? CarNumber,
    string? ClassColorHex);
