using TmrOverlay.Core.PitService;

namespace TmrOverlay.Core.Fuel.V2;

internal static partial class FuelV2FinishStrategyCalculator
{
    private const int MinimumPairedLaps = 5;

    private static FuelV2MatchedPaceLap[] QualifiedPairs(IReadOnlyList<FuelV2MatchedPaceLap> laps) =>
        laps.Where(lap => lap.Comparable && double.IsFinite(lap.NormalBurnLiters) && lap.NormalBurnLiters > 0d
            && double.IsFinite(lap.SavingBurnLiters) && lap.SavingBurnLiters > 0d
            && double.IsFinite(lap.PaceLossSeconds) && lap.PaceLossSeconds >= 0d)
            .ToArray();

    private static IEnumerable<PaceState> PaceStates(FuelV2MatchedPaceLap[] pairs,
        EstimateRange normal, EstimateRange saving, EstimateRange loss)
    {
        if (pairs.Length >= MinimumPairedLaps)
        {
            // Conditions move both burn rates together. Keep the measured saving
            // and time cost paired while varying shared burn calibration.
            foreach (var lap in pairs)
            foreach (var sharedScale in new[] { 1d - MinimumBurnUncertainty, 1d + MinimumBurnUncertainty })
            {
                var timeMargin = Math.Max(0.04d, lap.PaceLossSeconds * 0.05d);
                yield return new PaceState(lap.NormalBurnLiters * sharedScale, lap.SavingBurnLiters * sharedScale,
                    Math.Max(0d, lap.PaceLossSeconds - timeMargin), lap.PaceLossSeconds + timeMargin);
            }
            yield break;
        }

        foreach (var normalBurn in Bounds(normal))
        foreach (var savingBurn in Bounds(saving))
        {
            yield return new PaceState(normalBurn, savingBurn, loss.Lower, loss.Upper);
        }
    }

    private static FuelV2MatchedPitStop[] QualifiedStops(FuelV2FinishPitTiming service) =>
        service.MatchedStops.Where(stop => stop.Comparable
            && Positive(stop.PumpLitersPerSecond) && Nonnegative(stop.LaneLossSeconds)
            && Nonnegative(stop.TireSeconds) && (!service.TiresRequired || stop.TireSeconds > 0d)
            && stop.OverlapFraction is >= 0d and <= 1d && Nonnegative(stop.UnderDeliveryLiters)
            && Nonnegative(stop.OtherServiceSeconds)).ToArray();

    private static IEnumerable<ServiceState> ServiceStates(FuelV2FinishPitTiming service,
        FuelV2MatchedPitStop[] stops, EstimateRange? pump, EstimateRange? tires, EstimateRange? lane)
    {
        if (stops.Length >= MinimumConfirmedSamples)
        {
            foreach (var stop in stops)
            foreach (var pumpScale in new[] { 0.96d, 1.04d })
            {
                yield return new ServiceState(stop.PumpLitersPerSecond * pumpScale, stop.TireSeconds,
                    stop.LaneLossSeconds, service.TiresRequired ? stop.OverlapFraction : 0d,
                    stop.UnderDeliveryLiters, stop.OtherServiceSeconds);
            }
            yield break;
        }

        foreach (var mode in Modes(service.ExecutionMode))
        foreach (var pumpRate in Bounds(pump, 1d))
        foreach (var tireTime in Bounds(tires))
        foreach (var laneTime in Bounds(lane))
        {
            yield return new ServiceState(pumpRate, tireTime, laneTime,
                mode == PitServiceExecutionMode.Parallel ? 1d : 0d, 0d, 0d);
        }
    }

    private static ServiceState MidpointService(FuelV2FinishPitTiming service, FuelV2MatchedPitStop[] stops,
        EstimateRange? pump, EstimateRange? tires, EstimateRange? lane)
    {
        if (stops.Length >= MinimumConfirmedSamples)
        {
            return new ServiceState(stops.Average(x => x.PumpLitersPerSecond), stops.Average(x => x.TireSeconds),
                stops.Average(x => x.LaneLossSeconds), service.TiresRequired ? stops.Average(x => x.OverlapFraction) : 0d,
                stops.Average(x => x.UnderDeliveryLiters), stops.Average(x => x.OtherServiceSeconds));
        }

        return new ServiceState(pump?.Center ?? 1d, tires?.Center ?? 0d, lane?.Center ?? 0d,
            service.ExecutionMode switch
            {
                PitServiceExecutionMode.Sequential => 0d,
                PitServiceExecutionMode.Parallel => 1d,
                _ => 0.5d
            }, 0d, 0d);
    }

    private static BurnProfile BurnFor(double baseRate, FuelV2FinishConditionEvidence? conditions, bool saving)
    {
        var recent = saving ? conditions?.RecentSavingBurn : conditions?.RecentNormalBurn;
        var recentBurn = recent is null ? null : Estimate(recent, MinimumBurnUncertainty);
        return conditions is { } changed && recentBurn is { Confirmed: true }
            ? new BurnProfile(baseRate, Math.Max(baseRate, recentBurn.Upper), changed.FromDistanceLaps)
            : new BurnProfile(baseRate, baseRate, 0d);
    }

    private static bool ReadyForChangedConditions(FuelV2FinishConditionEvidence? conditions) =>
        conditions is null || (Nonnegative(conditions.FromDistanceLaps)
            && Estimate(conditions.RecentNormalBurn, MinimumBurnUncertainty)?.Confirmed == true
            && Estimate(conditions.RecentSavingBurn, MinimumBurnUncertainty)?.Confirmed == true);

    private static bool Positive(double value) => double.IsFinite(value) && value > 0d;

    private static bool Nonnegative(double value) => double.IsFinite(value) && value >= 0d;

    private readonly record struct PaceState(double NormalBurn, double SavingBurn, double LowerLoss, double UpperLoss);

    private readonly record struct BurnProfile(double BaseRate, double ChangedRate, double ChangeDistance)
    {
        public double To(double distance) =>
            BaseRate * distance + (ChangedRate - BaseRate) * Math.Max(0d, distance - ChangeDistance);
    }

    private readonly record struct ServiceState(double PumpRate, double TireSeconds, double LaneSeconds,
        double OverlapFraction, double UnderDeliveryLiters, double OtherServiceSeconds)
    {
        public double StopSeconds(double requestedLiters, bool tiresRequired)
        {
            var fuelSeconds = Math.Max(0d, requestedLiters - UnderDeliveryLiters) / PumpRate;
            var tires = tiresRequired ? TireSeconds : 0d;
            return LaneSeconds + OtherServiceSeconds + fuelSeconds + tires - OverlapFraction * Math.Min(fuelSeconds, tires);
        }
    }
}

internal sealed record FuelV2MatchedPaceLap(double NormalBurnLiters, double SavingBurnLiters,
    double PaceLossSeconds, bool Comparable);

internal sealed record FuelV2MatchedPitStop(double PumpLitersPerSecond, double TireSeconds, double LaneLossSeconds,
    double OverlapFraction, double UnderDeliveryLiters, double OtherServiceSeconds, bool Comparable);

internal sealed record FuelV2FinishConditionEvidence(double FromDistanceLaps,
    IReadOnlyList<double> RecentNormalBurn, IReadOnlyList<double> RecentSavingBurn);
