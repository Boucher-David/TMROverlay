namespace TmrOverlay.Core.Fuel.V2;

internal static class FuelV2SpotterForecastCalculator
{
    private const int MinimumHistorySamples = 5;

    public static FuelV2SpotterForecast? Estimate(FuelV2SpotterInputs input)
    {
        if (!input.HistoryMatchesCarLayoutBuildAndRules || !input.ContinuousProgress
            || !ValidProgress(input.Progress) || !Positive(input.EffectiveCapacityLiters))
        {
            return null;
        }

        var history = input.History.Where(row => ValidHistory(row, input.EffectiveCapacityLiters)).ToArray();
        if (history.Length < MinimumHistorySamples)
        {
            return null;
        }

        var checkpoint = input.LocalCheckpoint;
        if (checkpoint is not null && (checkpoint.EntryId != input.EntryId || checkpoint.RaceId != input.RaceId
            || !ValidProgress(checkpoint.Progress) || !AtOrBefore(checkpoint.Progress, input.Progress)
            || !Nonnegative(checkpoint.FuelLiters) || checkpoint.FuelLiters > input.EffectiveCapacityLiters))
        {
            checkpoint = null;
        }

        var visits = input.PitVisits.Where(visit => visit.EntryId == input.EntryId && visit.RaceId == input.RaceId
            && Nonnegative(visit.PitRoadSeconds) && ValidProgress(visit.ProgressAtExit)
            && AtOrBefore(visit.ProgressAtExit, input.Progress)).ToArray();
        var laneSeconds = Quantile(history.Select(row => row.LaneTransitSeconds), 0.5d);
        var minimumService = Quantile(history.Select(row => row.ServiceSeconds), 0.2d);
        var maximumService = Quantile(history.Select(row => row.ServiceSeconds), 0.8d);
        var firstPossibleService = laneSeconds + Math.Max(2d, minimumService * 0.45d);
        var possibleServices = visits.Where(visit => visit.PitRoadSeconds >= firstPossibleService)
            .OrderBy(visit => visit.ProgressAtExit.GreenLaps + visit.ProgressAtExit.CautionLaps).ToArray();
        var service = possibleServices.LastOrDefault();
        if (service is not null && checkpoint is not null
            && AtOrBefore(service.ProgressAtExit, checkpoint.Progress))
        {
            // The verified reading supersedes a visit that ended at or before it.
            service = null;
        }
        if (checkpoint is null && service is null && !input.WatchedFromGrid)
        {
            return null;
        }

        var origin = service?.ProgressAtExit ?? checkpoint?.Progress ?? new FuelV2ObservedDistance(0d, 0d);
        var greenDistance = input.Progress.GreenLaps - origin.GreenLaps;
        var cautionDistance = input.Progress.CautionLaps - origin.CautionLaps;
        var startSource = service is not null ? FuelV2SpotterSource.ObservedPitVisit
            : checkpoint is not null ? FuelV2SpotterSource.LocalFuelCheckpoint : FuelV2SpotterSource.HistoricalGrid;
        var checkpointAge = checkpoint is null ? double.PositiveInfinity
            : input.Progress.GreenLaps - checkpoint.Progress.GreenLaps
                + input.Progress.CautionLaps - checkpoint.Progress.CautionLaps;
        var nearbyLiveBurn = checkpointAge <= 8d
            ? checkpoint!.RecentGreenBurnSamples.Where(Positive).ToArray() : [];
        var liveWeight = nearbyLiveBurn.Length >= 3 ? 0.8d * (1d - checkpointAge / 8d) : 0d;
        var liveBurn = nearbyLiveBurn.Length >= 3 ? Quantile(nearbyLiveBurn, 0.5d) : 0d;
        var resemblesRoutineService = service is not null && RoutineDuration(service);
        var historicalCadence = Quantile(history.Select(row => (row.RoutineExitFuelLiters - row.RoutineStopReserveLiters)
            / row.GreenBurnLitersPerLap), 0.5d);
        var yellowRatio = Quantile(history.Select(row => row.CautionBurnLitersPerLap / row.GreenBurnLitersPerLap), 0.5d);
        var cadence = resemblesRoutineService
            ? RecentRoutineCadence(possibleServices, historicalCadence, yellowRatio, RoutineDuration)
            : null;

        var windows = history.Select(row =>
        {
            // A brief local sample can update a nearby spotter forecast. Its
            // influence expires as the stint drifts away from the observation.
            var burn = row.GreenBurnLitersPerLap * (1d - liveWeight) + liveBurn * liveWeight;
            var initialFuel = service is not null ? row.RoutineExitFuelLiters : checkpoint?.FuelLiters ?? row.GridFuelLiters;
            var consumed = greenDistance * burn + cautionDistance * row.CautionBurnLitersPerLap;
            return Math.Max(0d, (initialFuel - consumed - row.RoutineStopReserveLiters) / burn);
        }).ToArray();

        var expected = Quantile(windows, 0.5d);
        if (cadence is { } observed)
        {
            var fromCadence = Math.Max(0d, observed - greenDistance - cautionDistance * yellowRatio);
            expected = (expected + fromCadence) / 2d;
        }

        var lower = Quantile(windows, 0.1d);
        var upper = Quantile(windows, 0.9d);
        // Service duration leaves open both the no-refuel and full-fill
        // explanations. Never tighten a spotting window as if liters were seen.
        if (service is not null)
        {
            lower = 0d;
            var fullFill = history.Select(row => Math.Max(0d, (input.EffectiveCapacityLiters - row.RoutineStopReserveLiters
                - greenDistance * row.GreenBurnLitersPerLap - cautionDistance * row.CautionBurnLitersPerLap)
                / row.GreenBurnLitersPerLap));
            upper = Math.Max(upper, Quantile(fullFill, 0.9d));
        }

        var signal = service is not null && !resemblesRoutineService ? FuelV2SpotterSignal.Provisional
            : upper <= 2d ? FuelV2SpotterSignal.WindowOpen
            : lower > 2d ? FuelV2SpotterSignal.OutsideWindow : FuelV2SpotterSignal.Provisional;
        return new FuelV2SpotterForecast(startSource, expected, lower, upper, signal)
        {
            RoutineCadenceLaps = cadence
        };

        bool RoutineDuration(FuelV2SpotterPitVisit visit)
        {
            var duration = visit.PitRoadSeconds - laneSeconds;
            return duration >= minimumService * 0.7d && duration <= maximumService * 1.35d;
        }
    }

    private static double? RecentRoutineCadence(FuelV2SpotterPitVisit[] visits, double historicalLaps, double yellowRatio,
        Func<FuelV2SpotterPitVisit, bool> routineDuration)
    {
        var lengths = new List<double>(3);
        for (var index = visits.Length - 1; index > 0 && lengths.Count < 3; index--)
        {
            var earlier = visits[index - 1];
            var later = visits[index];
            if (!routineDuration(earlier) || !routineDuration(later)
                || !AtOrBefore(earlier.ProgressAtExit, later.ProgressAtExit))
            {
                break;
            }

            var usedDistance = later.ProgressAtExit.GreenLaps - earlier.ProgressAtExit.GreenLaps
                + (later.ProgressAtExit.CautionLaps - earlier.ProgressAtExit.CautionLaps) * yellowRatio;
            if (usedDistance < 0.76d * historicalLaps || usedDistance > 1.24d * historicalLaps)
            {
                break;
            }

            lengths.Add(usedDistance);
        }

        return lengths.Count == 3 && lengths.Max() - lengths.Min() <= Math.Max(2d, historicalLaps * 0.16d)
            ? Quantile(lengths, 0.5d) : null;
    }

    private static bool ValidHistory(FuelV2SpotterHistorySample row, double cap) =>
        Positive(row.GreenBurnLitersPerLap) && Positive(row.CautionBurnLitersPerLap)
        && row.CautionBurnLitersPerLap <= row.GreenBurnLitersPerLap
        && Positive(row.GridFuelLiters) && row.GridFuelLiters <= cap
        && Positive(row.RoutineExitFuelLiters) && row.RoutineExitFuelLiters <= cap
        && Nonnegative(row.RoutineStopReserveLiters) && row.RoutineStopReserveLiters < cap
        && Positive(row.LaneTransitSeconds) && Positive(row.ServiceSeconds);

    private static bool ValidProgress(FuelV2ObservedDistance progress) =>
        Nonnegative(progress.GreenLaps) && Nonnegative(progress.CautionLaps);

    private static bool AtOrBefore(FuelV2ObservedDistance earlier, FuelV2ObservedDistance later) =>
        earlier.GreenLaps <= later.GreenLaps && earlier.CautionLaps <= later.CautionLaps;

    private static double Quantile(IEnumerable<double> observations, double probability)
    {
        var values = observations.Order().ToArray();
        var index = (values.Length - 1) * probability;
        return values[(int)Math.Floor(index)] + (index % 1d)
            * (values[(int)Math.Ceiling(index)] - values[(int)Math.Floor(index)]);
    }

    private static bool Positive(double value) => double.IsFinite(value) && value > 0d;
    private static bool Nonnegative(double value) => double.IsFinite(value) && value >= 0d;
}

internal sealed record FuelV2ObservedDistance(double GreenLaps, double CautionLaps);

internal sealed record FuelV2SpotterHistorySample(double GreenBurnLitersPerLap, double CautionBurnLitersPerLap,
    double GridFuelLiters, double RoutineExitFuelLiters, double RoutineStopReserveLiters,
    double LaneTransitSeconds, double ServiceSeconds);

internal sealed record FuelV2SpotterLocalCheckpoint(string RaceId, string EntryId, FuelV2ObservedDistance Progress,
    double FuelLiters, IReadOnlyList<double> RecentGreenBurnSamples);

internal sealed record FuelV2SpotterPitVisit(string RaceId, string EntryId, FuelV2ObservedDistance ProgressAtExit,
    double PitRoadSeconds);

internal sealed record FuelV2SpotterInputs(string RaceId, string EntryId, FuelV2ObservedDistance Progress,
    double EffectiveCapacityLiters, bool ContinuousProgress, bool WatchedFromGrid,
    bool HistoryMatchesCarLayoutBuildAndRules, IReadOnlyList<FuelV2SpotterHistorySample> History,
    IReadOnlyList<FuelV2SpotterPitVisit> PitVisits, FuelV2SpotterLocalCheckpoint? LocalCheckpoint = null);

internal enum FuelV2SpotterSource { HistoricalGrid, ObservedPitVisit, LocalFuelCheckpoint }
internal enum FuelV2SpotterSignal { Provisional, OutsideWindow, WindowOpen }

// This is a window for the next routine fuel visit in green-equivalent laps.
// A spotter cannot see the tank level, the service selection, or future caution.
internal sealed record FuelV2SpotterForecast(FuelV2SpotterSource Source, double ExpectedLaps,
    double LowerLaps, double UpperLaps, FuelV2SpotterSignal Signal)
{
    public double? RoutineCadenceLaps { get; init; }
}
