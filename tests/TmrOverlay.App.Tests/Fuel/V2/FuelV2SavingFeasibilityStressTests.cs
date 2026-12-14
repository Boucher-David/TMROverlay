using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;
using Xunit.Abstractions;

namespace TmrOverlay.App.Tests.Fuel.V2;

public sealed class FuelV2SavingFeasibilityStressTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0.5d, "unrealistic", (int)FuelV2WorkbenchTone.Error, false)]
    [InlineData(2.549d, "unrealistic", (int)FuelV2WorkbenchTone.Error, false)]
    [InlineData(2.55d, "large save", (int)FuelV2WorkbenchTone.Warning, true)]
    [InlineData(2.6d, "large save", (int)FuelV2WorkbenchTone.Warning, true)]
    [InlineData(2.759d, "large save", (int)FuelV2WorkbenchTone.Warning, true)]
    [InlineData(2.76d, "save", (int)FuelV2WorkbenchTone.Warning, true)]
    [InlineData(2.799d, "save", (int)FuelV2WorkbenchTone.Warning, true)]
    [InlineData(2.8d, "save", (int)FuelV2WorkbenchTone.Warning, true)]
    [InlineData(2.84d, "save", (int)FuelV2WorkbenchTone.Warning, true)]
    [InlineData(3.0d, "tracking", (int)FuelV2WorkbenchTone.Success, true)]
    public void Workbench_ToneAndVisibilityAtRatioAndObservedBoundaries(
        double budgetPerLap,
        string expectedReason,
        int expectedTone,
        bool expectedVisibility)
    {
        var window = FuelSavingEvidence.ObserveLaps(includeCleanLaps: true, includeSlowLaps: true);
        var reference = FuelV2FuelPerLapCalculator.FromAcceptedLaps(
            window.CleanSamples.Select(sample => sample.FuelPerLapLiters).ToArray()).Last;
        var finish = FuelV2StintTargetsCalculator.From(
            budgetPerLap * FuelSavingEvidence.RemainingLaps,
            reference,
            FuelSavingEvidence.RemainingLaps,
            FuelSavingEvidence.RemainingLaps);
        var plan = Assert.Single(finish.Targets, target => target.Role == FuelV2StintTargetRole.Plan);

        Assert.Equal(budgetPerLap, Assert.IsType<double>(plan.RequiredFuelPerLap.Value), precision: 8);
        Assert.Equal(expectedReason, plan.ReasonLabel);
        Assert.Equal((FuelV2WorkbenchTone)expectedTone, plan.Tone);
        Assert.Equal(expectedVisibility, plan.DisplayEligible);
        var canFinishOnObservedPace = window.CleanSamples.Any(lap =>
            lap.FuelPerLapLiters * FuelSavingEvidence.RemainingLaps <= budgetPerLap * FuelSavingEvidence.RemainingLaps + 0.000001d);
        Assert.Equal(budgetPerLap >= 2.8d, canFinishOnObservedPace);
        output.WriteLine(
            $"Budget {budgetPerLap:0.000} L/lap, clean minimum 2.8, model {plan.ReasonLabel} ({plan.Tone}), observed finish feasible={canFinishOnObservedPace}");
    }

    [Fact]
    public void Workbench_WithNoCleanReference_ExposesArithmeticButCannotProveTracking()
    {
        var window = FuelSavingEvidence.ObserveLaps(includeCleanLaps: false, includeSlowLaps: true);
        Assert.Empty(window.CleanSamples);
        Assert.True(window.PitOrEdgeFuelUsedLiters > 0d);

        var finish = FuelV2StintTargetsCalculator.From(
            currentFuelLiters: 5d, referenceBurn: null,
            targetLaps: FuelSavingEvidence.RemainingLaps, remainingLaps: FuelSavingEvidence.RemainingLaps);
        var plan = Assert.Single(finish.Targets, target => target.Role == FuelV2StintTargetRole.Plan);

        Assert.Equal(0.5d, plan.RequiredFuelPerLap.Value);
        Assert.Null(finish.CurrentRangeLaps);
        Assert.Null(plan.SaveRequiredLitersPerLap);
        Assert.Equal(FuelV2WorkbenchTone.Info, plan.Tone);
        Assert.True(plan.DisplayEligible);
        Assert.Equal("tracking", plan.ReasonLabel);
        Assert.Equal("edge", finish.StatusLabel);
        output.WriteLine("Current staging gap: the candidate says tracking without a measured reference; it supplies no range or savings evidence.");
    }

    [Theory]
    [InlineData(0.5d, false, false)]
    [InlineData(2.49d, false, false)]
    [InlineData(2.5d, false, true)]
    [InlineData(2.6d, false, true)]
    [InlineData(2.84d, true, true)]
    [InlineData(3.0d, true, true)]
    public void Workbench_ExactHistoryWidensObservedBoundsWithoutPromotingThem(
        double budgetPerLap, bool currentEvidenceSupports, bool exactHistorySupports)
    {
        var greenLaps = FuelSavingEvidence.ObserveLaps(includeCleanLaps: true, includeSlowLaps: true).CleanSamples;
        var cleanBurns = greenLaps.Select(lap => lap.FuelPerLapLiters).ToArray();
        var live = FuelV2FuelPerLapCalculator.FromAcceptedLaps(cleanBurns);
        var withHistory = FuelV2FuelPerLapCalculator.FromAcceptedLaps(cleanBurns,
            new FuelV2FuelPerLapWindowOptions(
                MinSeed: FuelSavingEvidence.ExactHistoryMinimum,
                HistoricalNormalSeed: FuelSavingEvidence.ExactHistoryNormal));

        const double pitLossSeconds = 28d;
        const double normalPace = 90d;
        const double priorSavingPace = 92d;
        var laps = FuelSavingEvidence.RemainingLaps;
        var budget = budgetPerLap * laps;
        var pitTime = normalPace * laps + pitLossSeconds;
        var liveSupports = greenLaps.Any(lap => lap.FuelPerLapLiters * laps <= budget + 0.000001d
            && lap.ElapsedSeconds * laps <= pitTime);
        var historySupports = liveSupports || (2.5d * laps <= budget && priorSavingPace * laps <= pitTime);
        Assert.Equal(currentEvidenceSupports, liveSupports);
        Assert.Equal(exactHistorySupports, historySupports);

        Assert.Equal(2.8d, Assert.IsType<double>(live.Min?.Value), precision: 8);
        Assert.Equal(2.5d, withHistory.Min?.Value);
        Assert.False(withHistory.Min!.StrategyEligible);
        Assert.Equal(3d, withHistory.HistoricalNormal?.Value);
        Assert.False(withHistory.HistoricalNormal!.StrategyEligible);
        Assert.Equal(
            FuelV2RaceBurnEvidenceSelector.From(live).Burn?.Value,
            FuelV2RaceBurnEvidenceSelector.From(withHistory).Burn?.Value);

        var baseline = PlanFor(budget, laps, live.Last);
        var seeded = PlanFor(budget, laps, withHistory.Last);
        Assert.Equal(baseline.ReasonLabel, seeded.ReasonLabel);
        Assert.Equal(baseline.DisplayEligible, seeded.DisplayEligible);
        Assert.Equal(baseline.Tone, seeded.Tone);
        output.WriteLine($"Budget {budgetPerLap:0.00} L/lap: current bounds 2.80–3.00, exact prior 2.50–3.00, live supported={liveSupports}, with prior supported={historySupports}, staging stays {seeded.ReasonLabel}.");
    }

    [Theory]
    [InlineData(5181, false)]
    [InlineData(5182, false)]
    [InlineData(5183, false)]
    [InlineData(5184, false)]
    [InlineData(5181, true)]
    [InlineData(5182, true)]
    [InlineData(5183, true)]
    [InlineData(5184, true)]
    public void Workbench_SeededFinishScenarios_AuditAgainstIndependentObservedPlans(int seed, bool includeExactHistory)
    {
        const int casesPerCategory = 32;
        var random = new Random(seed);
        var hiddenRequiredPit = 0;
        var visibleBelowCleanBound = 0;
        var visibleSupportedSaving = 0;
        var trackingWithoutSaving = 0;
        var hiddenTimeLoss = 0;
        var visibleWithoutEvidence = 0;
        var belowCurrentBoundSupportedByHistory = 0;

        for (var index = 0; index < casesPerCategory; index++)
        {
            var laps = random.Next(4, 31);
            var normal = random.Next(250, 451) / 100d;
            var achieved = normal * (0.93d + random.NextDouble() * 0.035d);
            var normalPace = 72d + random.NextDouble() * 65d;
            var achievedPace = normalPace + 1.25d;
            var pitLoss = 45d + random.NextDouble() * 20d;
            (double Burn, double Pace)[] observations = [(normal, normalPace), (achieved, achievedPace)];
            var priorMinimum = normal * 0.875d;
            var priorPace = normalPace + 1d;
            var options = includeExactHistory
                ? new FuelV2FuelPerLapWindowOptions(
                    MinSeed: FuelSavingEvidence.Seed(priorMinimum, FuelV2BurnBucketId.Minimum),
                    HistoricalNormalSeed: FuelSavingEvidence.Seed(normal, FuelV2BurnBucketId.HistoricalNormal))
                : null;
            var windows = FuelV2FuelPerLapCalculator.FromAcceptedLaps([achieved, normal], options);
            var reference = windows.Last;
            var low = normal * (0.25d + random.NextDouble() * 0.55d);
            var belowAchieved = (normal * 0.86d + achieved) / 2d;
            var supported = (achieved + normal) / 2d;
            var covered = normal * (1.01d + random.NextDouble() * 0.09d);
            var slowObservations = new[] { (Burn: normal, Pace: normalPace), (Burn: achieved, Pace: normalPace + pitLoss / laps + 1d) };

            var lowBudget = low * laps;
            Assert.DoesNotContain(observations, lap => lap.Burn * laps <= lowBudget);
            var pitRequired = PlanFor(lowBudget, laps, reference);
            Assert.False(pitRequired.DisplayEligible);
            Assert.Equal(FuelV2WorkbenchTone.Error, pitRequired.Tone);
            hiddenRequiredPit++;

            var belowBudget = belowAchieved * laps;
            Assert.DoesNotContain(observations, lap => lap.Burn * laps <= belowBudget);
            if (includeExactHistory)
            {
                Assert.True(priorMinimum * laps <= belowBudget);
                Assert.True(priorPace * laps < normalPace * laps + pitLoss);
                Assert.Equal(priorMinimum, windows.Min?.Value);
                Assert.False(windows.Min!.StrategyEligible);
                belowCurrentBoundSupportedByHistory++;
            }
            var belowEvidence = PlanFor(belowBudget, laps, reference);
            Assert.True(belowEvidence.DisplayEligible);
            Assert.Equal(FuelV2WorkbenchTone.Warning, belowEvidence.Tone);
            visibleBelowCleanBound++;

            var supportedBudget = supported * laps;
            var observedSaving = Assert.Single(observations, lap => lap.Burn * laps <= supportedBudget);
            Assert.True(observedSaving.Pace * laps < normalPace * laps + pitLoss);
            var feasible = PlanFor(supportedBudget, laps, reference);
            Assert.True(feasible.DisplayEligible);
            Assert.Equal(FuelV2WorkbenchTone.Warning, feasible.Tone);
            visibleSupportedSaving++;

            var coveredBudget = covered * laps;
            Assert.True(normal * laps < coveredBudget);
            var tracking = PlanFor(coveredBudget, laps, reference);
            Assert.True(tracking.DisplayEligible);
            Assert.Equal(FuelV2WorkbenchTone.Success, tracking.Tone);
            Assert.Equal(0d, tracking.SaveRequiredLitersPerLap);
            trackingWithoutSaving++;

            var slowSaving = Assert.Single(slowObservations, lap => lap.Burn * laps <= supportedBudget);
            Assert.True(slowSaving.Pace * laps > normalPace * laps + pitLoss);
            var timeContext = new FuelV2StintTargetTimeContext(pitLoss, (slowSaving.Pace - normalPace) * laps);
            var slow = PlanFor(supportedBudget, laps, reference, timeContext);
            Assert.False(slow.DisplayEligible);
            Assert.Equal("not worth time", slow.ReasonLabel);
            hiddenTimeLoss++;

            var unknown = PlanFor(lowBudget, laps, reference: null);
            Assert.True(unknown.DisplayEligible);
            Assert.Equal(FuelV2WorkbenchTone.Info, unknown.Tone);
            Assert.Null(unknown.SaveRequiredLitersPerLap);
            visibleWithoutEvidence++;
        }

        output.WriteLine(
            $"seed={seed} exact-history={includeExactHistory} cases={casesPerCategory * 6} required-pit-hidden={hiddenRequiredPit} "
            + $"below-clean-bound-visible={visibleBelowCleanBound} observed-save-visible={visibleSupportedSaving} "
            + $"covered-tracking={trackingWithoutSaving} time-loss-hidden={hiddenTimeLoss} unknown-visible={visibleWithoutEvidence} "
            + $"below-current-bound-supported-by-history={belowCurrentBoundSupportedByHistory}");
    }

    private static FuelV2StintTargetCell PlanFor(
        double fuel, int laps, FuelV2Scalar? reference, FuelV2StintTargetTimeContext? timeContext = null)
    {
        var options = timeContext is null
            ? null
            : new FuelV2StintTargetsOptions(TargetTimeContexts: new Dictionary<int, FuelV2StintTargetTimeContext>
            {
                [laps] = timeContext
            });
        var finish = FuelV2StintTargetsCalculator.From(fuel, reference, laps, laps, options);
        return Assert.Single(finish.Targets, target => target.Role == FuelV2StintTargetRole.Plan);
    }

    [Theory]
    [MemberData(nameof(FuelEnduranceCheckpoint.Cases), MemberType = typeof(FuelEnduranceCheckpoint))]
    public void EnduranceSaving_ComparesStintAndFinishTargetsAtTimedCheckpoints(int hours, string phase)
    {
        var checkpoint = FuelEnduranceCheckpoint.At(hours, phase, paceSeconds: 90d);
        var context = new HistoricalSessionContext
        {
            Car = new HistoricalCarIdentity { CarPath = "endurance-saving", DriverCarFuelMaxLiters = 65d },
            Track = new HistoricalTrackIdentity { TrackName = "endurance-saving", TrackConfigName = "full" },
            Session = checkpoint.SessionIdentity,
            Conditions = new HistoricalSessionInfoConditions()
        };
        var raceBudget = FuelV2LapBudgetStaging.Estimate(
            context, checkpoint.Session, checkpoint.LocalProgress, checkpoint.LeaderProgress,
            classLeaderProgressLaps: null, checkpoint.PaceSeconds, "rolling overall leader pace");
        const double reserve = 2d;
        var remaining = Assert.IsType<int>(raceBudget.PrimaryLapsRemaining);
        Assert.Equal(LiveRaceLapBudgetSource.TimedLiveClock, raceBudget.ProjectionSource);
        Assert.True(remaining > 0);
        // A full-race fuel target would be meaningless early or halfway through.
        // Those phases evaluate one achievable stint. The late target is to the finish.
        var targetLaps = phase switch { "early" => 16, "mid" => 18, _ => remaining };
        Assert.True(targetLaps <= remaining);
        var historyChanges = 0;
        var withEvidenceTimeGain = 0;
        var withEvidenceTimeLoss = 0;
        foreach (var budgetPerLap in new[] { 0.5d, 2.55d, 2.6d, 2.79d, 2.8d, 2.84d, 2.95d, 3d })
        foreach (var pitSecondsSaved in new[] { 0d, 2d, 28d, 50d })
        {
            var tank = budgetPerLap * targetLaps + reserve;
            Assert.InRange(tank, reserve, 65d);
            var normal = FuelV2FuelPerLapCalculator.FromAcceptedLaps([2.8d, 3d]).Last;
            var withHistory = FuelV2FuelPerLapCalculator.FromAcceptedLaps([2.8d, 3d],
                new FuelV2FuelPerLapWindowOptions(
                    MinSeed: FuelSavingEvidence.ExactHistoryMinimum,
                    HistoricalNormalSeed: FuelSavingEvidence.ExactHistoryNormal));

            // Scenario truth supplies observed two-second pace loss only when
            // a lap demonstrated the requested burn. No conclusion follows
            // from budget arithmetic alone or from the historical mean.
            var currentSupports = budgetPerLap >= 2.8d;
            var priorSupports = budgetPerLap >= 2.5d;
            var paceLossSeconds = budgetPerLap >= 3d ? 0d : 2d * targetLaps;
            var current = Candidate(normal, currentSupports);
            var prior = Candidate(withHistory.Last, priorSupports);
            Assert.Equal(budgetPerLap, Assert.IsType<double>(current.RequiredFuelPerLap.Value), precision: 8);
            Assert.Equal(current.RequiredFuelPerLap.Value, prior.RequiredFuelPerLap.Value);
            Assert.Equal(3d, current.ReferenceBurn?.Value);
            Assert.Equal(3d, prior.ReferenceBurn?.Value);
            if (!priorSupports)
            {
                Assert.Null(prior.StrategyDeltaSeconds);
                Assert.False(prior.DisplayEligible);
                Assert.Equal("unrealistic", prior.ReasonLabel);
            }
            else
            {
                Assert.Equal(pitSecondsSaved - paceLossSeconds, Assert.IsType<double>(prior.StrategyDeltaSeconds), precision: 8);
                if (pitSecondsSaved < paceLossSeconds)
                {
                    Assert.False(prior.DisplayEligible);
                    Assert.Equal("not worth time", prior.ReasonLabel);
                    withEvidenceTimeLoss++;
                }
                else if (pitSecondsSaved > paceLossSeconds)
                {
                    Assert.True(prior.DisplayEligible);
                    Assert.Equal("time gain", prior.ReasonLabel);
                    withEvidenceTimeGain++;
                }
            }

            if (prior.ReasonLabel != current.ReasonLabel)
            {
                Assert.False(currentSupports);
                Assert.True(priorSupports);
                Assert.Null(current.StrategyDeltaSeconds);
                historyChanges++;
            }

            FuelV2StintTargetCell Candidate(FuelV2Scalar? burn, bool demonstrated)
            {
                var options = new FuelV2StintTargetsOptions(
                    ReserveFuelLiters: reserve,
                    TargetTimeContexts: !demonstrated ? null : new Dictionary<int, FuelV2StintTargetTimeContext>
                    {
                        [targetLaps] = new(pitSecondsSaved, paceLossSeconds)
                    });
                var model = FuelV2StintTargetsCalculator.From(tank, burn, targetLaps, remaining, options);
                return Assert.Single(model.Targets, item => item.Role == FuelV2StintTargetRole.Plan);
            }
        }

        Assert.True(historyChanges > 0);
        output.WriteLine(
            $"Saving phase {hours}h {phase}: timed budget {remaining}, {(phase == "late" ? "finish" : "stint")} target {targetLaps}; "
            + $"32 distinct targets / 64 paired cases; historical paired pace changed reason in {historyChanges}, "
            + $"observed time gain {withEvidenceTimeGain}, observed time loss {withEvidenceTimeLoss}.");
    }
}

internal static class FuelSavingEvidence
{
    internal const int RemainingLaps = 10;
    internal static readonly DateTimeOffset RaceTime = new(2026, 7, 14, 12, 0, 0, TimeSpan.Zero);
    internal static readonly FuelV2Scalar ExactHistoryNormal = Seed(3d, FuelV2BurnBucketId.HistoricalNormal);
    internal static readonly FuelV2Scalar ExactHistoryMinimum = Seed(2.5d, FuelV2BurnBucketId.Minimum);

    internal static FuelV2Scalar Seed(double liters, FuelV2BurnBucketId bucket)
    {
        return FuelV2Scalar.From(liters, "classified same car/layout race history", FuelV2Confidence.Seeded,
            burnBucketId: bucket,
            burnSource: bucket == FuelV2BurnBucketId.HistoricalNormal
                ? FuelV2BurnSource.HistoricalNormal
                : FuelV2BurnSource.HistoricalSeed,
            sampleCount: 12);
    }

    internal static LiveFuelPerLapWindow ObserveLaps(bool includeCleanLaps, bool includeSlowLaps)
    {
        var estimator = new LiveFuelPerLapWindowEstimator();
        var fuel = 65d;
        var seconds = 0;
        var lap = 0;
        var window = estimator.Update(Sample(seconds++, lap++, fuel));
        window = estimator.Update(Sample(seconds, lap, fuel));
        if (includeCleanLaps)
        {
            foreach (var (burn, pace) in new[] { (3d, 90), (3d, 90), (2.8d, 92), (3d, 90), (3d, 90) })
            {
                fuel -= burn;
                seconds += pace;
                window = estimator.Update(Sample(seconds, ++lap, fuel));
            }
        }

        if (includeSlowLaps)
        {
            const int cautionFlag = 0x00004000;
            window = estimator.Update(Sample(seconds + 70, lap, fuel - 0.25d, distance: 0.5d, flags: cautionFlag));
            fuel -= 0.5d;
            seconds += 140;
            window = estimator.Update(Sample(seconds, ++lap, fuel, flags: cautionFlag));
            window = estimator.Update(Sample(seconds + 70, lap, fuel - 0.35d, distance: 0.5d, onPitRoad: true));
            window = estimator.Update(Sample(seconds + 140, lap + 1, fuel - 0.7d));
        }

        return window;
    }

    private static HistoricalTelemetrySample Sample(
        int seconds, int lap, double fuel, double distance = 0d, int flags = 0, bool onPitRoad = false)
    {
        return new HistoricalTelemetrySample(
            CapturedAtUtc: RaceTime.AddSeconds(seconds),
            SessionTime: seconds,
            SessionTick: seconds * 60,
            SessionInfoUpdate: 1,
            IsOnTrack: true,
            IsInGarage: false,
            OnPitRoad: onPitRoad,
            PitstopActive: false,
            PlayerCarInPitStall: false,
            FuelLevelLiters: fuel,
            FuelLevelPercent: fuel / 65d,
            FuelUsePerHourKg: 0d,
            SpeedMetersPerSecond: 48d,
            Lap: lap + 1,
            LapCompleted: lap,
            LapDistPct: distance,
            LapLastLapTimeSeconds: null,
            LapBestLapTimeSeconds: null,
            AirTempC: 20d,
            TrackTempCrewC: 25d,
            TrackWetness: 0,
            WeatherDeclaredWet: false,
            PlayerTireCompound: 0,
            SessionState: 4,
            SessionFlags: flags,
            PlayerCarIdx: 10,
            FocusCarIdx: 10,
            PlayerTrackSurface: onPitRoad ? 2 : 3);
    }
}

internal sealed record FuelEnduranceCheckpoint(int Hours, string Phase, double PaceSeconds, int CompletedLaps)
{
    internal double TotalSeconds => Hours * 3600d;
    internal double LocalProgress => CompletedLaps + 0.99d;
    internal double LeaderProgress => LocalProgress + 0.36d;
    internal double ElapsedSeconds => LocalProgress * PaceSeconds;

    internal HistoricalSessionIdentity SessionIdentity => new()
    {
        SessionType = "Race",
        SessionTime = FormattableString.Invariant($"{TotalSeconds} sec"),
        SessionLaps = "unlimited"
    };

    internal LiveSessionModel Session => LiveSessionModel.Empty with
    {
        HasData = true,
        Quality = LiveModelQuality.Reliable,
        SessionType = "Race",
        SessionState = 4,
        SessionTimeSeconds = ElapsedSeconds,
        SessionTimeRemainSeconds = TotalSeconds - ElapsedSeconds,
        SessionTimeTotalSeconds = TotalSeconds,
        SessionLapsRemain = 32767,
        SessionLapsTotal = 32767
    };

    public static IEnumerable<object[]> Cases()
    {
        foreach (var hours in new[] { 4, 6, 12, 24 })
        foreach (var phase in new[] { "early", "mid", "late" })
        {
            yield return [hours, phase];
        }
    }

    internal static FuelEnduranceCheckpoint At(int hours, string phase, double paceSeconds)
    {
        var total = hours * 3600d;
        var elapsed = phase switch
        {
            "early" => total * 0.125d,
            "mid" => total * 0.5d,
            "late" => total - 9.7d * paceSeconds,
            _ => throw new ArgumentOutOfRangeException(nameof(phase))
        };
        var completed = (int)Math.Floor(elapsed / paceSeconds - 0.99d);
        return new FuelEnduranceCheckpoint(hours, phase, paceSeconds, completed);
    }
}
