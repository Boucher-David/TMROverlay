namespace TmrOverlay.Core.Fuel.V2;

internal static partial class FuelV2FinishStrategyCalculator
{
    private const double CrossingToleranceSeconds = 0.000001d;

    private static FuelV2FinishStrategyComparison CompareTimed(FuelV2FinishStrategyInputs input,
        FuelV2TimedFinishEvidence timed, PaceState[] paces, ServiceState[] services, ServiceState midpoint,
        double centerPaceLoss, FuelV2FinishFuelPlan normalPlan, FuelV2FinishFuelPlan savingPlan,
        BurnProfile normalReference, BurnProfile savingReference)
    {
        var center = CompareAt(timed.ExpectedFlagSeconds,
            PathFor(normalPlan, timed.NormalLapSeconds, midpoint, normalReference),
            PathFor(savingPlan, timed.NormalLapSeconds + centerPaceLoss, midpoint, savingReference));
        var lowerCrossings = center.SavingCrossingDelta;
        var upperCrossings = center.SavingCrossingDelta;
        double? lowerSeconds = center.SavingCrossingDelta == 0 ? center.SavingSeconds : null;
        double? upperSeconds = lowerSeconds;
        var favorsSaving = center.FavorsSaving;
        var favorsNormal = center.FavorsNormal;
        foreach (var service in services)
        foreach (var pace in paces)
        foreach (var normalSeconds in new[] { timed.FastNormalLapSeconds, timed.NormalLapSeconds, timed.SlowNormalLapSeconds })
        foreach (var savingLoss in new[] { pace.LowerLoss, pace.UpperLoss })
        {
            var normal = PathFor(normalPlan, normalSeconds, service, BurnFor(pace.NormalBurn, input.ConditionBurn, false));
            var saving = PathFor(savingPlan, normalSeconds + savingLoss, service, BurnFor(pace.SavingBurn, input.ConditionBurn, true));
            foreach (var comparison in CompareTimedPaths(timed, normal, saving))
            {
                lowerCrossings = Math.Min(lowerCrossings, comparison.SavingCrossingDelta);
                upperCrossings = Math.Max(upperCrossings, comparison.SavingCrossingDelta);
                if (comparison.SavingCrossingDelta == 0)
                {
                    lowerSeconds = Math.Min(lowerSeconds ?? comparison.SavingSeconds, comparison.SavingSeconds);
                    upperSeconds = Math.Max(upperSeconds ?? comparison.SavingSeconds, comparison.SavingSeconds);
                }

                favorsSaving &= comparison.FavorsSaving;
                favorsNormal &= comparison.FavorsNormal;
            }
        }

        var call = favorsSaving ? FuelV2FinishStrategyCall.Save
            : favorsNormal ? FuelV2FinishStrategyCall.Normal : FuelV2FinishStrategyCall.Hold;
        return new FuelV2FinishStrategyComparison(call, center.SavingCrossingDelta == 0 ? center.SavingSeconds : null,
            lowerSeconds, upperSeconds, normalPlan, savingPlan,
            call == FuelV2FinishStrategyCall.Hold ? "timed scoring or pace estimates overlap" : "timed scoring and fuel feasible")
        {
            ExpectedSavingCrossingDelta = center.SavingCrossingDelta,
            LowerSavingCrossingDelta = lowerCrossings,
            UpperSavingCrossingDelta = upperCrossings
        };

        TimedPath PathFor(FuelV2FinishFuelPlan plan, double lapSeconds, ServiceState service, BurnProfile burn) =>
            new(timed.FirstCrossingDistance, lapSeconds, plan.StopRequired ? input.PitDistance : null,
                Cost(input, plan, burn, service));
    }

    private static bool ValidTimedRace(FuelV2TimedFinishEvidence timed) =>
        timed.FirstCrossingDistance is > 0d and <= 1d
        && Positive(timed.FastNormalLapSeconds) && Positive(timed.NormalLapSeconds)
        && Positive(timed.SlowNormalLapSeconds) && Nonnegative(timed.EarliestFlagSeconds)
        && timed.FastNormalLapSeconds <= timed.NormalLapSeconds && timed.NormalLapSeconds <= timed.SlowNormalLapSeconds
        && timed.EarliestFlagSeconds <= timed.ExpectedFlagSeconds && timed.ExpectedFlagSeconds <= timed.LatestFlagSeconds
        && double.IsFinite(timed.LatestFlagSeconds) && timed.LatestFlagSeconds / timed.FastNormalLapSeconds < 10000d
        && (timed.LatestFlagSeconds - timed.EarliestFlagSeconds) / timed.FastNormalLapSeconds < 20d;

    private static double FurthestTimedDistance(FuelV2TimedFinishEvidence timed, double fastestLapSeconds) =>
        new TimedPath(timed.FirstCrossingDistance, fastestLapSeconds, null, 0d)
            .FinishDistance(timed.LatestFlagSeconds);

    private static IEnumerable<TimedComparison> CompareTimedPaths(FuelV2TimedFinishEvidence timed,
        TimedPath normal, TimedPath saving)
    {
        yield return CompareAt(timed.EarliestFlagSeconds, normal, saving);
        yield return CompareAt(timed.LatestFlagSeconds, normal, saving);

        // The verdict can change at either car's scoring crossing. Check
        // both sides of each crossing, as well as both ends of the flag window.
        foreach (var path in new[] { normal, saving })
        {
            var start = path.FinishDistance(timed.EarliestFlagSeconds);
            var last = path.FinishDistance(timed.LatestFlagSeconds);
            for (var distance = start; distance < last - 0.5d; distance++)
            {
                var boundary = path.CrossingSeconds(distance);
                if (boundary >= timed.EarliestFlagSeconds && boundary <= timed.LatestFlagSeconds)
                {
                    yield return CompareAt(boundary, normal, saving);
                    yield return CompareAt(Math.Min(timed.LatestFlagSeconds, boundary + 2d * CrossingToleranceSeconds),
                        normal, saving);
                }
            }
        }
    }

    private static TimedComparison CompareAt(double flag, TimedPath normal, TimedPath saving)
    {
        var normalDistance = normal.FinishDistance(flag);
        var savingDistance = saving.FinishDistance(flag);
        return new TimedComparison((int)Math.Round(savingDistance - normalDistance),
            normal.CrossingSeconds(normalDistance) - saving.CrossingSeconds(savingDistance));
    }

    private readonly record struct TimedComparison(int SavingCrossingDelta, double SavingSeconds)
    {
        public bool FavorsSaving => SavingCrossingDelta > 0
            || (SavingCrossingDelta == 0 && SavingSeconds > MinimumTimeGainSeconds);

        public bool FavorsNormal => SavingCrossingDelta < 0
            || (SavingCrossingDelta == 0 && SavingSeconds < -MinimumTimeGainSeconds);
    }

    private readonly record struct TimedPath(double FirstCrossingDistance, double LapSeconds, double? PitDistance,
        double PitDelaySeconds)
    {
        public double CrossingSeconds(double distance) =>
            distance * LapSeconds + (PitDistance is { } pit && distance > pit + Tolerance ? PitDelaySeconds : 0d);

        public double FinishDistance(double flagSeconds)
        {
            var withoutStop = NextCrossing((flagSeconds - CrossingToleranceSeconds) / LapSeconds);
            if (PitDistance is not { } pit || withoutStop <= pit + Tolerance)
            {
                return withoutStop;
            }

            // A stop after a scoring line cannot delay that scoring line.
            var firstAfterPit = FirstCrossingDistance + Math.Max(0d, Math.Floor(pit - FirstCrossingDistance + Tolerance) + 1d);
            return Math.Max(firstAfterPit, NextCrossing((flagSeconds - PitDelaySeconds - CrossingToleranceSeconds) / LapSeconds));
        }

        private double NextCrossing(double distance) =>
            FirstCrossingDistance + Math.Max(0d, Math.Ceiling(distance - FirstCrossingDistance));
    }
}

internal sealed record FuelV2TimedFinishEvidence(double FirstCrossingDistance,
    double EarliestFlagSeconds, double ExpectedFlagSeconds, double LatestFlagSeconds,
    double FastNormalLapSeconds, double NormalLapSeconds, double SlowNormalLapSeconds);
