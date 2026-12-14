using TmrOverlay.Core.PitService;

namespace TmrOverlay.Core.Fuel.V2;

internal static partial class FuelV2FinishStrategyCalculator
{
    private const int MinimumConfirmedSamples = 3;
    private const double MinimumTimeGainSeconds = 1d;
    private const double MinimumBurnUncertainty = 0.035d;
    private const double Tolerance = 0.000001d;

    public static FuelV2FinishFuelEstimate? EstimateFuel(FuelV2LapBudgetProjection budget,
        IReadOnlyList<double> normalBurnSamples)
    {
        if (budget.ScoringDistance is not { } distance || !double.IsFinite(distance) || distance < 0d
            || Estimate(normalBurnSamples, MinimumBurnUncertainty) is not { } burn)
        {
            return null;
        }

        var upperDistance = budget.CanDriveFuelAdvice ? budget.ConservativeScoringDistance : null;
        var expected = distance * burn.Center;
        var conservative = upperDistance * burn.Upper;
        return double.IsFinite(expected)
            ? new FuelV2FinishFuelEstimate(expected, conservative is { } liters && double.IsFinite(liters) && burn.Confirmed
                ? liters : null)
            : null;
    }

    public static FuelV2FinishStrategyComparison Compare(FuelV2FinishStrategyInputs input)
    {
        if (!Valid(input))
        {
            return Holding("finish or tank evidence unavailable");
        }

        var pairs = QualifiedPairs(input.MatchedPaceLaps);
        var usePairs = pairs.Length >= MinimumPairedLaps;
        var normal = Estimate(usePairs ? pairs.Select(lap => lap.NormalBurnLiters).ToArray() : input.NormalBurnSamples,
            MinimumBurnUncertainty);
        var saving = Estimate(usePairs ? pairs.Select(lap => lap.SavingBurnLiters).ToArray() : input.SavingBurnSamples,
            MinimumBurnUncertainty);
        var paceLoss = Estimate(usePairs ? pairs.Select(lap => lap.PaceLossSeconds).ToArray() : input.PairedPaceLossSeconds,
            0.05d, nonnegative: true);
        if (normal is null || saving is null || paceLoss is null)
        {
            return Holding("matched fuel and pace evidence unavailable");
        }

        var pump = Estimate(input.Service.PumpLitersPerSecond, 0.04d);
        var tires = Estimate(input.Service.TireSeconds, 0.04d, nonnegative: true);
        var lane = Estimate(input.Service.LaneLossSeconds, 0.025d, nonnegative: true);
        var stops = QualifiedStops(input.Service);
        var midpoint = MidpointService(input.Service, stops, pump, tires, lane);
        var normalReference = BurnFor(normal.Center, null, false);
        var savingReference = BurnFor(saving.Center, null, true);
        var normalPoint = FuelPlan(input, input.ExpectedDistance, normalReference, normalReference, 0d);
        var savePoint = FuelPlan(input, input.ExpectedDistance, savingReference, savingReference, 0d);
        var pointDelta = normalPoint is not null && savePoint is not null
            ? PointDelta(input, normalPoint, savePoint, paceLoss.Center, pump, tires, lane, stops, midpoint)
            : null;

        if (!input.FinishAndCapacityQualified || !normal.Confirmed || !saving.Confirmed || !paceLoss.Confirmed
            || (input.MatchedPaceLaps.Count > 0 && !usePairs) || !ReadyForChangedConditions(input.ConditionBurn)
            || saving.Center > normal.Center || saving.Center < 0.85d * normal.Center)
        {
            return Holding("finish, capacity or saving evidence provisional", pointDelta);
        }

        var timed = input.TimedFinish;
        var paceStates = PaceStates(pairs, normal, saving, paceLoss).ToArray();
        var underDelivery = stops.Length >= MinimumConfirmedSamples ? stops.Max(stop => stop.UnderDeliveryLiters) : 0d;
        var normalDistance = timed is null ? input.UpperDistance
            : Math.Max(input.UpperDistance, FurthestTimedDistance(timed, timed.FastNormalLapSeconds));
        var savingDistance = timed is null ? input.UpperDistance
            : Math.Max(input.UpperDistance, FurthestTimedDistance(timed,
                timed.FastNormalLapSeconds + paceStates.Min(pace => pace.LowerLoss)));
        var normalUpper = BurnFor(Math.Max(normal.Upper, paceStates.Max(pace => pace.NormalBurn)),
            input.ConditionBurn, false);
        var savingUpper = BurnFor(Math.Max(saving.Upper, paceStates.Max(pace => pace.SavingBurn)),
            input.ConditionBurn, true);
        var normalSafe = FuelPlan(input, normalDistance, normalUpper, normalReference, underDelivery);
        var saveSafe = FuelPlan(input, savingDistance, savingUpper, savingReference, underDelivery);
        if (normalSafe is null || saveSafe is null)
        {
            return Holding("pit reach or exit fuel infeasible", pointDelta, normalSafe, saveSafe);
        }

        if (!CanCompareStops(input.Service, normalSafe, saveSafe, pump, tires, lane, stops.Length))
        {
            return Holding("pit timing incomplete", pointDelta, normalSafe, saveSafe);
        }

        var services = ServiceStates(input.Service, stops, pump, tires, lane).ToArray();
        if (timed is not null)
        {
            return CompareTimed(input, timed, paceStates, services, midpoint, paceLoss.Center, normalSafe, saveSafe,
                normalReference, savingReference);
        }

        var minDelta = double.PositiveInfinity;
        var maxDelta = double.NegativeInfinity;
        foreach (var service in services)
        foreach (var pace in paceStates)
        {
            var normalBurn = BurnFor(pace.NormalBurn, input.ConditionBurn, false);
            var savingBurn = BurnFor(pace.SavingBurn, input.ConditionBurn, true);
            var normalStop = Cost(input, normalSafe, normalBurn, service);
            var saveStop = Cost(input, saveSafe, savingBurn, service);
            var bestNormalStop = CouldSkip(input, pace.NormalBurn) ? 0d : normalStop;
            var bestSavingStop = CouldSkip(input, pace.SavingBurn) ? 0d : saveStop;
            minDelta = Math.Min(minDelta, bestNormalStop - saveStop - input.UpperDistance * pace.UpperLoss);
            maxDelta = Math.Max(maxDelta, normalStop - bestSavingStop - input.LowerDistance * pace.LowerLoss);
        }

        var call = minDelta > MinimumTimeGainSeconds && pointDelta > MinimumTimeGainSeconds
            ? FuelV2FinishStrategyCall.Save
            : maxDelta < -MinimumTimeGainSeconds && pointDelta < -MinimumTimeGainSeconds ? FuelV2FinishStrategyCall.Normal
            : FuelV2FinishStrategyCall.Hold;
        return new(call, pointDelta, minDelta, maxDelta, normalSafe, saveSafe,
            call == FuelV2FinishStrategyCall.Hold ? "time ranges overlap" : "fuel feasible and time gain supported");
    }

    private static bool CouldSkip(FuelV2FinishStrategyInputs input, double burn) =>
        !input.TireStopRequired && input.CurrentFuelLiters >= input.LowerDistance * burn + input.ReserveLiters;

    private static bool Valid(FuelV2FinishStrategyInputs input) =>
        Positive(input.LowerDistance) && double.IsFinite(input.UpperDistance)
        && input.LowerDistance <= input.ExpectedDistance && input.ExpectedDistance <= input.UpperDistance
        && Nonnegative(input.CurrentFuelLiters) && Positive(input.CapacityLiters)
        && input.CurrentFuelLiters <= input.CapacityLiters
        && Nonnegative(input.ReserveLiters) && input.ReserveLiters < input.CapacityLiters
        && (input.TimedFinish is null || ValidTimedRace(input.TimedFinish));

    private static FuelV2FinishFuelPlan? FuelPlan(FuelV2FinishStrategyInputs input,
        double distance, BurnProfile upperBurn, BurnProfile referenceBurn, double underDelivery)
    {
        var finishBurn = upperBurn.To(distance);
        if (!double.IsFinite(finishBurn))
        {
            return null;
        }

        if (!input.TireStopRequired && input.CurrentFuelLiters + Tolerance >= finishBurn + input.ReserveLiters)
        {
            return new FuelV2FinishFuelPlan(false, 0d, 0d, 0d);
        }

        if (input.PitDistance is not { } pit || !Nonnegative(pit) || pit >= input.LowerDistance)
        {
            return null;
        }

        var arrivalBurn = upperBurn.To(pit);
        var conservativeArrival = input.CurrentFuelLiters - arrivalBurn;
        var referenceArrival = input.CurrentFuelLiters - referenceBurn.To(pit);
        var exitTarget = finishBurn - arrivalBurn + input.ReserveLiters;
        if (conservativeArrival + Tolerance < input.ReserveLiters || exitTarget > input.CapacityLiters + Tolerance)
        {
            return null;
        }

        var plannedAdd = FuelV2FillTargetCalculator.RequestToReach(exitTarget, conservativeArrival,
            input.CapacityLiters, underDelivery);
        var referenceAdd = FuelV2FillTargetCalculator.RequestToReach(exitTarget, Math.Max(0d, referenceArrival),
            input.CapacityLiters, underDelivery);
        return plannedAdd is { } add && referenceAdd is { } reference
            ? new FuelV2FinishFuelPlan(true, exitTarget, reference, add) : null;
    }

    private static bool CanCompareStops(FuelV2FinishPitTiming service,
        FuelV2FinishFuelPlan normal, FuelV2FinishFuelPlan saving, EstimateRange? pump, EstimateRange? tires,
        EstimateRange? lane, int matchedStops)
    {
        if (!normal.StopRequired && !saving.StopRequired)
        {
            return true;
        }

        if (service.MatchedStops.Count > 0)
        {
            return service.ApplicabilityQualified && matchedStops >= MinimumConfirmedSamples;
        }

        if (normal.StopRequired != saving.StopRequired && (!service.ApplicabilityQualified || lane?.Confirmed != true))
        {
            return false;
        }

        var mayFuel = normal.PlannedUpperAddLiters > Tolerance || saving.PlannedUpperAddLiters > Tolerance;
        return !mayFuel || (service.ApplicabilityQualified && pump?.Confirmed == true
            && (service.ExecutionMode == PitServiceExecutionMode.Sequential || !service.TiresRequired || tires?.Confirmed == true));
    }

    private static double? PointDelta(FuelV2FinishStrategyInputs input, FuelV2FinishFuelPlan normal,
        FuelV2FinishFuelPlan saving, double paceLoss, EstimateRange? pump, EstimateRange? tires, EstimateRange? lane,
        FuelV2MatchedPitStop[] stops, ServiceState midpoint)
    {
        var mayFuel = normal.ReferenceAddLiters > Tolerance || saving.ReferenceAddLiters > Tolerance;
        if (stops.Length < MinimumConfirmedSamples && ((normal.StopRequired != saving.StopRequired && lane is null)
            || (mayFuel && pump is null) || (mayFuel && input.TireStopRequired
                && input.Service.ExecutionMode != PitServiceExecutionMode.Sequential && tires is null)))
        {
            return null;
        }

        var normalSeconds = normal.StopRequired ? midpoint.StopSeconds(normal.ReferenceAddLiters, input.TireStopRequired) : 0d;
        var savingSeconds = saving.StopRequired ? midpoint.StopSeconds(saving.ReferenceAddLiters, input.TireStopRequired) : 0d;
        return normalSeconds - savingSeconds - input.ExpectedDistance * paceLoss;
    }

    private static double Cost(FuelV2FinishStrategyInputs input, FuelV2FinishFuelPlan plan, BurnProfile burn,
        ServiceState service)
    {
        if (!plan.StopRequired)
        {
            return 0d;
        }

        var arrival = input.CurrentFuelLiters - burn.To(input.PitDistance!.Value);
        var actualRequest = Math.Min(input.CapacityLiters - arrival, plan.PlannedUpperAddLiters);
        return service.StopSeconds(actualRequest, input.TireStopRequired);
    }

    private static PitServiceExecutionMode[] Modes(PitServiceExecutionMode mode) =>
        mode == PitServiceExecutionMode.Unknown
            ? [PitServiceExecutionMode.Sequential, PitServiceExecutionMode.Parallel] : [mode];

    private static double[] Bounds(EstimateRange? range, double missing = 0d) =>
        range is { } valid ? [valid.Lower, valid.Upper] : [missing];

    private static EstimateRange? Estimate(IReadOnlyList<double> observations, double relativeFloor, bool nonnegative = false)
    {
        var values = observations.Where(x => double.IsFinite(x) && (nonnegative ? x >= 0d : x > 0d)).Order().ToArray();
        if (values.Length == 0)
        {
            return null;
        }

        var median = Median(values);
        var deviation = Median(values.Select(value => Math.Abs(value - median)).Order().ToArray());
        var floor = Math.Max(relativeFloor * median, nonnegative ? 0.04d : 0.0001d);
        var scale = Math.Max(floor, 1.4826d * deviation);
        var radius = 3d * scale;
        var center = values.Average(value => Math.Clamp(value, median - radius, median + radius));
        var margin = Math.Max(floor, 1.65d * scale / Math.Sqrt(Math.Min(values.Length, MinimumConfirmedSamples)));
        return new EstimateRange(center, Math.Max(nonnegative ? 0d : Tolerance, center - margin),
            center + margin, values.Length >= MinimumConfirmedSamples);
    }

    private static double Median(double[] values) =>
        values[values.Length / 2] / 2d + values[(values.Length - 1) / 2] / 2d;

    private static FuelV2FinishStrategyComparison Holding(string reason, double? delta = null,
        FuelV2FinishFuelPlan? normal = null, FuelV2FinishFuelPlan? saving = null) =>
        new(FuelV2FinishStrategyCall.Hold, delta, null, null, normal, saving, reason);

    private sealed record EstimateRange(double Center, double Lower, double Upper, bool Confirmed);
}

internal sealed record FuelV2FinishFuelEstimate(double ExpectedLiters, double? ConservativeLiters);

internal sealed record FuelV2FinishPitTiming(PitServiceExecutionMode ExecutionMode, bool ApplicabilityQualified,
    bool TiresRequired, IReadOnlyList<double> PumpLitersPerSecond, IReadOnlyList<double> TireSeconds,
    IReadOnlyList<double> LaneLossSeconds)
{
    public IReadOnlyList<FuelV2MatchedPitStop> MatchedStops { get; init; } = [];
}

internal sealed record FuelV2FinishStrategyInputs(
    double ExpectedDistance, double LowerDistance, double UpperDistance, double? PitDistance,
    double CurrentFuelLiters, double CapacityLiters, double ReserveLiters, bool FinishAndCapacityQualified,
    IReadOnlyList<double> NormalBurnSamples, IReadOnlyList<double> SavingBurnSamples,
    IReadOnlyList<double> PairedPaceLossSeconds, FuelV2FinishPitTiming Service)
{
    public bool TireStopRequired => Service.TiresRequired;
    public FuelV2FinishConditionEvidence? ConditionBurn { get; init; }
    public IReadOnlyList<FuelV2MatchedPaceLap> MatchedPaceLaps { get; init; } = [];
    public FuelV2TimedFinishEvidence? TimedFinish { get; init; }
}

internal sealed record FuelV2FinishFuelPlan(bool StopRequired, double ExitFuelTargetLiters,
    double ReferenceAddLiters, double PlannedUpperAddLiters);

internal enum FuelV2FinishStrategyCall { Hold, Normal, Save }

internal sealed record FuelV2FinishStrategyComparison(FuelV2FinishStrategyCall Call, double? ExpectedDeltaSeconds,
    double? LowerDeltaSeconds, double? UpperDeltaSeconds, FuelV2FinishFuelPlan? NormalFuel,
    FuelV2FinishFuelPlan? SavingFuel, string Reason)
{
    public int? ExpectedSavingCrossingDelta { get; init; }
    public int? LowerSavingCrossingDelta { get; init; }
    public int? UpperSavingCrossingDelta { get; init; }
}
