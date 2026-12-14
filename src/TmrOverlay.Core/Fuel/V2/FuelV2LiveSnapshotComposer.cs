using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.Core.Fuel.V2;

// The live adapter is deliberately thin: it turns already-normalized telemetry
// facts into the immutable V2 composition inputs. It does not choose a
// strategy burn profile, invent a pit target, or reconstruct the accepted lap
// span from the legacy fuel aggregate. Those are separate policy owners.
internal static class FuelV2LiveSnapshotComposer
{
    public static FuelV2ComposedSnapshot From(
        LiveTelemetrySnapshot snapshot,
        FuelV2LiveSnapshotOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var safeOptions = options ?? FuelV2LiveSnapshotOptions.Default;
        if (!snapshot.HasFrameForCurrentContext
            || !snapshot.HasSessionInfoForCurrentCollection)
        {
            return UnavailableComposition();
        }

        var models = snapshot.CompleteModels();
        var fuel = snapshot.Fuel.HasValidFuel
            ? snapshot.Fuel
            : models.FuelPit.Fuel;
        var capacity = FuelV2EffectiveCapacityResolver.From(
            snapshot.Context.Car.DriverCarFuelMaxLiters,
            snapshot.Context.FuelCapacityRules.DriverCarMaxFuelPercent,
            snapshot.Context.FuelCapacityRules.CarClassMaxFuelPercent,
            safeOptions.MaximumObservedFuelLiters);
        var checkpoints = FuelV2FuelCheckpointCalculator.From(
            capacity,
            new FuelV2FuelCheckpointInputs(CurrentFuelLiters: fuel.FuelLevelLiters));
        var cleanBurn = snapshot.FuelPerLapWindow.CleanSamples
            .Select(sample => sample.FuelPerLapLiters).ToArray();
        var windows = FuelV2FuelPerLapCalculator.FromAcceptedLaps(
            cleanBurn,
            new FuelV2FuelPerLapWindowOptions(
                AllowPartialWindows: safeOptions.AllowPartialFuelWindows,
                PartialFiveLapMinimumSampleCount: safeOptions.PartialFiveLapMinimumSampleCount,
                PartialTenLapMinimumSampleCount: safeOptions.PartialTenLapMinimumSampleCount,
                MaxSeed: safeOptions.MaxSeed,
                MinSeed: safeOptions.MinSeed,
                QualifyingSeed: safeOptions.QualifyingSeed,
                HistoricalNormalSeed: safeOptions.HistoricalNormalSeed));
        var projection = models.RaceProjection;
        var lapOptions = safeOptions.LapBudgetOptions ?? LiveRaceLapBudgetOptions.None;
        var raceProgress = models.RaceProgress;
        lapOptions = lapOptions with
        {
            StrategyPaceSeconds = lapOptions.StrategyPaceSeconds ?? projection.TeamPaceSeconds ?? raceProgress.StrategyLapTimeSeconds,
            StrategyPaceSource = lapOptions.StrategyPaceSource ?? (projection.TeamPaceSeconds is not null
                ? projection.TeamPaceSource : raceProgress.StrategyLapTimeSource),
            LeaderPaceProvisional = lapOptions.LeaderPaceProvisional || projection.OverallLeaderPaceIsProvisional
        };
        var racePace = projection.OverallLeaderPaceSeconds
            ?? (projection.OverallLeaderPaceCarIdx is null ? raceProgress.RacePaceSeconds : null);
        var racePaceSource = projection.OverallLeaderPaceSeconds is not null
            ? projection.OverallLeaderPaceSource : raceProgress.RacePaceSource;
        if (projection.PaceTransitionActive || LiveRaceControlFlags.HasFullCoursePaceTransition(models.Session.SessionFlags))
        {
            // The latest SDK lap can be a pacing lap, including after green
            // returns. Keep already-qualified rolling pace or wait for clean evidence.
            // A measured lap from the same leader can provide provisional
            // caution context. The SDK last-lap fallback cannot qualify it.
            double? cleanLeaderPace = projection.OverallLeaderPaceSampleCount > 0 || !projection.OverallLeaderPaceIsProvisional
                ? projection.OverallLeaderPaceSeconds : null;
            racePace = cleanLeaderPace ?? lapOptions.CleanRacePaceSeconds;
            racePaceSource = cleanLeaderPace is not null
                ? projection.OverallLeaderPaceSource
                : lapOptions.CleanRacePaceSource ?? "waiting for clean pace";
            lapOptions = lapOptions with
            {
                PaceContaminated = true,
                CleanRacePaceSeconds = racePace,
                CleanRacePaceSource = racePaceSource,
                StrategyPaceSeconds = projection.TeamPaceSeconds,
                StrategyPaceSource = projection.TeamPaceSource
            };
        }

        var lapBudget = FuelV2LapBudgetStaging.Estimate(
            snapshot.Context,
            models.Session,
            raceProgress.StrategyCarProgressLaps,
            raceProgress.OverallLeaderProgressLaps,
            raceProgress.ClassLeaderProgressLaps,
            racePace,
            racePaceSource,
            lapOptions);

        return FuelV2SnapshotComposer.From(new FuelV2SnapshotCompositionInputs(
            LapBudget: lapBudget,
            FuelCheckpoints: checkpoints,
            BurnWindows: windows,
            // A route-aware pit target is a later owner. Passing an absent
            // target keeps factual range available without allowing this
            // adapter to manufacture a fuel-add or pit request.
            Boundary: new FuelV2BoundaryComposition(
                TargetLaps: null,
                ReserveLiters: 0d,
                PitLaneFuelLiters: 0d),
            // Likewise, target usage and plan selection require the evidence
            // selector and lifecycle policy. Empty targets are intentionally
            // different from a guessed one-lap target.
            TargetUsage: new FuelV2TargetUsageComposition(
                FuelBudgetCheckpointKind: FuelV2FuelCheckpointKind.Current,
                ReferenceBurnBucketId: null,
                TargetLaps: []),
            Plan: null)) with
        {
            FinishFuel = FuelV2FinishStrategyCalculator.EstimateFuel(lapBudget, cleanBurn),
            FinishStrategy = ComposeFinishStrategy(lapBudget, checkpoints, cleanBurn, safeOptions.FinishStrategyEvidence)
        };
    }

    private static FuelV2FinishStrategyComparison? ComposeFinishStrategy(FuelV2LapBudgetProjection lapBudget,
        FuelV2FuelCheckpointSnapshot checkpoints, IReadOnlyList<double> cleanBurn, FuelV2LiveFinishStrategyEvidence? evidence)
    {
        if (evidence is null || lapBudget.ScoringDistance is not { } distance
            || checkpoints.Current?.Liters is not { } fuel || checkpoints.Capacity.EffectiveCapacityLiters is not { } capacity)
        {
            return null;
        }

        var upperDistance = lapBudget.ConservativeScoringDistance;
        return FuelV2FinishStrategyCalculator.Compare(new FuelV2FinishStrategyInputs(
            distance, Math.Max(0d, distance - 1d), upperDistance ?? distance, evidence.PitDistance,
            fuel, capacity, evidence.ReserveLiters,
            lapBudget.CanDriveFuelAdvice && checkpoints.Capacity.CanDriveFuelAdvice && upperDistance.HasValue,
            cleanBurn, evidence.SavingBurnSamples, evidence.PairedPaceLossSeconds, evidence.Service)
        {
            ConditionBurn = evidence.ConditionBurn,
            MatchedPaceLaps = evidence.MatchedPaceLaps,
            TimedFinish = evidence.TimedFinish
        });
    }

    private static FuelV2ComposedSnapshot UnavailableComposition()
    {
        var capacity = FuelV2EffectiveCapacityResolver.From(
            physicalTankCapacityLiters: null,
            driverCarMaxFuelPercent: null,
            carClassMaxFuelPercent: null,
            maxObservedFuelLiters: null);
        var checkpoints = FuelV2FuelCheckpointCalculator.From(capacity);
        var windows = FuelV2FuelPerLapCalculator.FromAcceptedLaps([]);
        var lapBudget = new FuelV2LapBudgetProjection(
            PrimaryLapsRemaining: null,
            PossibleLapsRemaining: null,
            EstimatedFinishLap: null,
            ProjectionSource: LiveRaceLapBudgetSource.Unavailable,
            ActionableSource: LiveRaceLapBudgetSource.Unavailable,
            Confidence: LiveRaceLapBudgetConfidence.Blocked,
            CanDriveFuelAdvice: false,
            StateFlags: []);

        return FuelV2SnapshotComposer.From(new FuelV2SnapshotCompositionInputs(
            LapBudget: lapBudget,
            FuelCheckpoints: checkpoints,
            BurnWindows: windows,
            Boundary: new FuelV2BoundaryComposition(
                TargetLaps: null,
                ReserveLiters: 0d,
                PitLaneFuelLiters: 0d),
            TargetUsage: new FuelV2TargetUsageComposition(
                FuelBudgetCheckpointKind: FuelV2FuelCheckpointKind.Current,
                ReferenceBurnBucketId: null,
                TargetLaps: []),
            Plan: null));
    }
}

internal sealed record FuelV2LiveSnapshotOptions(
    double? MaximumObservedFuelLiters = null,
    bool AllowPartialFuelWindows = false,
    int PartialFiveLapMinimumSampleCount = 3,
    int PartialTenLapMinimumSampleCount = 6,
    FuelV2Scalar? MaxSeed = null,
    FuelV2Scalar? MinSeed = null,
    FuelV2Scalar? QualifyingSeed = null,
    FuelV2Scalar? HistoricalNormalSeed = null,
    LiveRaceLapBudgetOptions? LapBudgetOptions = null,
    FuelV2LiveFinishStrategyEvidence? FinishStrategyEvidence = null)
{
    public static FuelV2LiveSnapshotOptions Default { get; } = new();
}

// Caller-supplied, matched evidence. Raw rules and ordinary clean laps alone
// cannot identify an achieved saving pace or calibrate pit-service timing.
internal sealed record FuelV2LiveFinishStrategyEvidence(
    double? PitDistance, double ReserveLiters, IReadOnlyList<double> SavingBurnSamples,
    IReadOnlyList<double> PairedPaceLossSeconds, FuelV2FinishPitTiming Service)
{
    public FuelV2FinishConditionEvidence? ConditionBurn { get; init; }
    public IReadOnlyList<FuelV2MatchedPaceLap> MatchedPaceLaps { get; init; } = [];
    public FuelV2TimedFinishEvidence? TimedFinish { get; init; }
}
