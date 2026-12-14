using System.Globalization;
using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;
using Xunit.Abstractions;

namespace TmrOverlay.App.Tests.Fuel;

public sealed partial class FuelRaceForecastSweepTests(ITestOutputHelper output)
{
    private const int Seed = 2187213;
    private const int ScenarioCount = 4096;
    private const double Epsilon = 1e-8;

    private static readonly CarProfile[] Profiles =
    [
        // The BMW uses the observed first timed Lime Rock lap as a seed.
        new("BMW M2 short road", "bmwm2g87", "limerock 2019 classic", 64.10d, 0.5853d, 90d, 0.52d, 0.71d),
        new("GT3 road", "porsche992rgt3", "spa up", 121d, 2.9d, 100d, 2.5d, 3d),
        new("Prototype", "dallarap217", "daytona 2011 road", 97d, 2.6d, 75d, 2.5d, 3d),
        new("Stock car oval", "stockcars chevy2022", "charlotte 2018 oval", 31d, 1.28d, 68d, 1.10d, 1.47d)
    ];

    private static readonly int[] TimedDurationsSeconds = [2700, 7200, 14400, 86400];
    private static readonly double[] NearLineOffsetsSeconds = [-0.03d, 0.03d, -0.2d, 0.2d, -0.8d, 0.8d, -3d, 3d];
    private static readonly double[] FuelOffsetsLiters = [-1.5d, -0.35d, -0.08d, 0.08d, 0.35d, 1.5d];
    private static readonly int[] BurnSampleCounts = [0, 1, 4, 5, 9, 10];

    [Fact]
    public void RaceStart_WithComfortableFuelSurplusNeedsNoStopAfterGreenBurnIsMeasured()
    {
        bool[] timedOptions = [false, true];
        bool[] historyOptions = [false, true];
        var races = 0;
        foreach (var profile in Profiles)
        foreach (var timed in timedOptions)
        for (var laps = 6; laps <= 13; laps++)
        {
            const double reserveLiters = 2d;
            const int completedGreenLaps = 5;
            var timingLimit = timed ? (int)((laps - 0.35d) * profile.PaceSeconds) : 0;
            var fuel = laps * profile.BurnLiters + reserveLiters + 2d * profile.BurnLiters;
            var start = new Scenario(
                Index: ScenarioCount + races,
                Profile: profile,
                DurationSeconds: timingLimit,
                FixedTotal: timed ? null : laps,
                PublishedRemainingLaps: timed ? null : laps,
                ClockRemaining: timingLimit,
                LeaderProgress: 0d,
                LocalProgress: 0d,
                ObservedLeaderPace: profile.PaceSeconds,
                LocalPace: profile.PaceSeconds,
                BaseBurnLiters: profile.BurnLiters,
                AcceptedSamples: [],
                HistoryBurnLiters: profile.BurnLiters,
                Regime: BurnRegime.Steady,
                DriverCapacityFraction: 1d,
                TankFuelLiters: fuel,
                ReserveLiters: reserveLiters,
                HasExactPaceControl: true,
                FrameNearExpiryBoundary: false);
            var observedFinish = ObserveFinish(start);
            Assert.Equal(laps, observedFinish.Crossings);
            Assert.InRange(fuel, observedFinish.BurnLiters + reserveLiters, profile.PhysicalCapacityLiters);
            var afterFiveLaps = start with
            {
                ClockRemaining = timed ? timingLimit - completedGreenLaps * profile.PaceSeconds : 0d,
                PublishedRemainingLaps = timed ? null : laps - completedGreenLaps,
                LeaderProgress = completedGreenLaps,
                LocalProgress = completedGreenLaps,
                AcceptedSamples = Enumerable.Repeat(profile.BurnLiters, completedGreenLaps).ToArray(),
                TankFuelLiters = fuel - completedGreenLaps * profile.BurnLiters
            };

            foreach (var exactHistory in historyOptions)
            {
                var startingForecast = Predict(start, exactHistory);
                Assert.Equal(laps, startingForecast.V2LapBudget.PrimaryLapsRemaining);
                Assert.False(startingForecast.V1CanDriveAdvice);
                if (exactHistory)
                {
                    AssertNear(observedFinish.BurnLiters, startingForecast.V1Burn, start);
                    AssertNear(observedFinish.BurnLiters, startingForecast.V2Burn, start);
                }
                else
                {
                    Assert.Null(startingForecast.V1Burn);
                    Assert.Null(startingForecast.V2Burn);
                    Assert.False(startingForecast.V2CanDriveAdvice);
                }

                var observedRemaining = ObserveFinish(afterFiveLaps);
                var forecast = Predict(afterFiveLaps, exactHistory);
                Assert.True(forecast.V1CanDriveAdvice, afterFiveLaps.Label);
                AssertNear(observedRemaining.BurnLiters, forecast.V1Burn, afterFiveLaps);
                AssertNear(observedRemaining.BurnLiters, forecast.V2Burn, afterFiveLaps);
                Assert.Equal(0d, forecast.V1RefuelNeedLiters);
                Assert.Equal(0, forecast.V1PlannedStopCount);
                Assert.True(forecast.V2Burn + reserveLiters < afterFiveLaps.TankFuelLiters, afterFiveLaps.Label);
            }

            races++;
        }

        Assert.Equal(64, races);
        output.WriteLine($"{races} no-stop races from green, fixed-lap and timed. Compared two evidence checkpoints with and without exact history in each race.");
    }

    [Fact]
    public void TimedFinish_Case28AllowsTheLocalCarToTakeTheCheckeredAfterPassingTheInitialLeader()
    {
        var scenario = Generate(28);
        var opponentAfterExpiry = FinishLineCrossings(
            scenario, scenario.LeaderProgress, scenario.ObservedLeaderPace)
            .First(crossing => crossing.ElapsedSeconds >= scenario.ClockRemaining);
        var observed = ObserveFinish(scenario);

        Assert.Equal(86400, scenario.DurationSeconds);
        Assert.True(scenario.LocalProgress < scenario.LeaderProgress);
        Assert.Equal(273, observed.Crossings);
        var checkered = Assert.IsType<TimedCheckered>(observed.Checkered);
        Assert.True(checkered.LocalCarTookCheckered);
        Assert.True(checkered.ElapsedSeconds >= scenario.ClockRemaining);
        Assert.InRange(opponentAfterExpiry.ElapsedSeconds - checkered.ElapsedSeconds, 43d, 44d);

        var finishWithFixedLeader = FinishLineCrossings(scenario, scenario.LocalProgress, scenario.LocalPace)
            .First(crossing => crossing.ElapsedSeconds >= opponentAfterExpiry.ElapsedSeconds);
        Assert.Equal(274, finishWithFixedLeader.CompletedLaps - (int)Math.Floor(scenario.LocalProgress));
        Assert.True(observed.BurnLiters < finishWithFixedLeader.FuelUsedLiters);
    }

    [Fact]
    public void RaceForecast_Measures4096SeededRacesAgainstIndependentCrossingAndFuelTrajectories()
    {
        var outcomes = new List<PairedOutcome>(ScenarioCount);
        for (var index = 0; index < ScenarioCount; index++)
        {
            var scenario = Generate(index);
            var observed = ObserveFinish(scenario);
            var withoutHistory = Predict(scenario, includeExactHistory: false);
            var exactHistory = Predict(scenario, includeExactHistory: true);

            Assert.True(observed.Crossings > 0 && double.IsFinite(observed.BurnLiters), scenario.Label);
            Assert.Equal(withoutHistory.V2LapBudget.PrimaryLapsRemaining, exactHistory.V2LapBudget.PrimaryLapsRemaining);
            Assert.True(withoutHistory.V2LapBudget.PrimaryLapsRemaining is > 0, scenario.Label);
            AssertNear(scenario.EffectiveCapacityLiters, withoutHistory.EffectiveCapacityLiters, scenario);
            AssertNear(scenario.EffectiveCapacityLiters, exactHistory.EffectiveCapacityLiters, scenario);
            if (scenario.HasExactPaceControl)
            {
                Assert.Equal(observed.Crossings, withoutHistory.V2LapBudget.PrimaryLapsRemaining);
                AssertNear(observed.EquivalentLaps, withoutHistory.V1Laps, scenario);
                AssertNear(observed.BurnLiters, withoutHistory.V1Burn, scenario);
                AssertNear(observed.BurnLiters, exactHistory.V1Burn, scenario);
            }

            if (scenario.PublishedRemainingLaps is { } published)
            {
                Assert.Equal(published, withoutHistory.V2LapBudget.PrimaryLapsRemaining);
                Assert.Equal(LiveRaceLapBudgetSource.PublishedLapsRemaining, withoutHistory.V2LapBudget.ActionableSource);
            }

            if (scenario.PaceContaminated && scenario.DurationSeconds != 0)
            {
                Assert.False(withoutHistory.V2CanDriveAdvice, scenario.Label);
                Assert.False(exactHistory.V2CanDriveAdvice, scenario.Label);
            }

            if (scenario.AcceptedSamples.Count == 0)
            {
                Assert.Null(withoutHistory.V1Burn);
                Assert.Null(withoutHistory.V2Burn);
                Assert.False(withoutHistory.V2CanDriveAdvice, scenario.Label);
                Assert.True(exactHistory.V1Burn is > 0d, scenario.Label);
                Assert.True(exactHistory.V2Burn is > 0d, scenario.Label);
            }

            outcomes.Add(new PairedOutcome(scenario, observed, withoutHistory, exactHistory));
        }

        Assert.All(TimedDurationsSeconds, duration =>
            Assert.True(outcomes.Count(row => row.Scenario.DurationSeconds == duration) >= 800));
        Assert.Equal(5, outcomes.Select(row => row.Scenario.DurationSeconds).Distinct().Count());
        Assert.True(outcomes.Count(row => row.Scenario.HasExactPaceControl) >= 600);
        Assert.True(outcomes.Count(row => row.Scenario.FrameNearExpiryBoundary) >= 1000);
        Assert.True(outcomes.Count(row => row.Scenario.TankFuelLiters < row.Observed.BurnLiters + row.Scenario.ReserveLiters) >= 500);
        Assert.True(outcomes.Count(row => row.Scenario.HistoryBurnLiters is >= 2.5d and <= 3d) >= 2000);
        Assert.True(outcomes.Count(row => row.Scenario.AcceptedSamples.Count == 0) >= 400);

        output.WriteLine($"Seed {Seed}, {outcomes.Count} races and {outcomes.Count * 2} forecast evaluations.");
        output.WriteLine("Each index is independently reproducible. Both versions of a pair use the same future and fuel level.");
        output.WriteLine("Exact-combo history seeds are synthetic, including 2.50–3.00 L/lap for GT3 and Prototype. No real history accuracy is implied.");
        output.WriteLine("V2 combines staging and burn selection components. The comparison does not certify exposed V2 overlay advice.");
        output.WriteLine("Signed burn error = forecast minus independently simulated observed burn. Negative values are optimistic.");
        foreach (var duration in outcomes.GroupBy(row => row.Scenario.DurationSeconds).OrderBy(group => group.Key))
        {
            var title = duration.Key == 0 ? "fixed lap" : $"{duration.Key / 60}m timed";
            var lapErrors = duration.Select(row => row.WithoutHistory.V2LapBudget.PrimaryLapsRemaining!.Value - row.Observed.Crossings).ToArray();
            output.WriteLine($"{title}: exact V2 whole laps {lapErrors.Count(error => error == 0)}/{lapErrors.Length}, under {lapErrors.Count(error => error < 0)}, over {lapErrors.Count(error => error > 0)}");
            Report($"{title} V1 no history", duration.Select(row => row.WithHistory(false)), row => row.Forecast.V1Burn, row => row.Forecast.V1CanDriveAdvice);
            Report($"{title} V1 exact history", duration.Select(row => row.WithHistory(true)), row => row.Forecast.V1Burn, row => row.Forecast.V1CanDriveAdvice);
            Report($"{title} V2 no history", duration.Select(row => row.WithHistory(false)), row => row.Forecast.V2Burn, row => row.Forecast.V2CanDriveAdvice);
            Report($"{title} V2 exact history", duration.Select(row => row.WithHistory(true)), row => row.Forecast.V2Burn, row => row.Forecast.V2CanDriveAdvice);
        }

        ReportHistoryEffect("V1", outcomes, forecast => forecast.V1Burn);
        ReportHistoryEffect("V2", outcomes, forecast => forecast.V2Burn);
        var v2EligibleInBothModes = outcomes
            .Where(row => HasEligibleV2Forecast(row.WithoutHistory) && HasEligibleV2Forecast(row.ExactHistory))
            .ToArray();
        var v2NewlyEligibleWithHistory = outcomes
            .Where(row => !HasEligibleV2Forecast(row.WithoutHistory) && HasEligibleV2Forecast(row.ExactHistory))
            .ToArray();
        Report("V2 eligible in both modes, no history", v2EligibleInBothModes.Select(row => row.WithHistory(false)),
            row => row.Forecast.V2Burn, row => row.Forecast.V2CanDriveAdvice);
        Report("V2 eligible in both modes, exact history", v2EligibleInBothModes.Select(row => row.WithHistory(true)),
            row => row.Forecast.V2Burn, row => row.Forecast.V2CanDriveAdvice);
        Report("V2 newly eligible with exact history", v2NewlyEligibleWithHistory.Select(row => row.WithHistory(true)),
            row => row.Forecast.V2Burn, row => row.Forecast.V2CanDriveAdvice);
        output.WriteLine($"History held a higher V2 estimate in {outcomes.Count(row => row.ExactHistory.V2BurnState == FuelV2RaceBurnEvidenceSelectionState.HeldConservative)} races.");
        output.WriteLine($"{outcomes.Count(row => row.Scenario.FrameNearExpiryBoundary)} forecasts deliberately start near a possible expiry crossing.");
        output.WriteLine($"{outcomes.Count(row => row.Scenario.LocalProgress < row.Scenario.LeaderProgress && row.Observed.Checkered?.LocalCarTookCheckered == true)} timed scenarios have the local car take the checkered after starting behind.");

        var optimistic = outcomes.Where(row => row.ExactHistory.V2CanDriveAdvice && row.ExactHistory.V2Burn.HasValue)
            .OrderBy(row => row.ExactHistory.V2Burn!.Value - row.Observed.BurnLiters)
            .Take(3);
        foreach (var example in optimistic)
        {
            output.WriteLine(FormattableString.Invariant(
                $"{example.Scenario.Label}: observed {example.Observed.Crossings} crossings/{example.Observed.BurnLiters:F2} L and V2 {example.ExactHistory.V2LapBudget.PrimaryLapsRemaining} laps/no history {example.WithoutHistory.V2Burn:F2} L/exact history {example.ExactHistory.V2Burn:F2} L, {example.ExactHistory.V2LapBudget.Confidence}, {example.ExactHistory.V2BurnState}"));
        }
    }

    private static bool HasEligibleV2Forecast(Forecast forecast) => forecast.V2CanDriveAdvice && forecast.V2Burn.HasValue;

    private void ReportHistoryEffect(string label, IReadOnlyCollection<PairedOutcome> pairs, Func<Forecast, double?> burn)
    {
        var compared = pairs.Where(row => burn(row.WithoutHistory).HasValue && burn(row.ExactHistory).HasValue).ToArray();
        var changed = compared.Where(row => Math.Abs(burn(row.WithoutHistory)!.Value - burn(row.ExactHistory)!.Value) > Epsilon).ToArray();
        var improved = changed.Count(row =>
            Math.Abs(burn(row.ExactHistory)!.Value - row.Observed.BurnLiters)
            < Math.Abs(burn(row.WithoutHistory)!.Value - row.Observed.BurnLiters) - Epsilon);
        var worsened = changed.Count(row =>
            Math.Abs(burn(row.ExactHistory)!.Value - row.Observed.BurnLiters)
            > Math.Abs(burn(row.WithoutHistory)!.Value - row.Observed.BurnLiters) + Epsilon);
        var newlyAvailable = pairs.Count(row => !burn(row.WithoutHistory).HasValue && burn(row.ExactHistory).HasValue);
        output.WriteLine($"{label} paired history effect: newly available {newlyAvailable}, changed {changed.Length}/{compared.Length} comparable forecasts, improved {improved}, worsened {worsened}, tied {changed.Length - improved - worsened}.");
    }

    private void Report(
        string label,
        IEnumerable<Outcome> outcomes,
        Func<Outcome, double?> burnForecast,
        Func<Outcome, bool> adviceEligible)
    {
        var available = outcomes
            .Where(row => burnForecast(row).HasValue)
            .Select(row => (Row: row, Predicted: burnForecast(row)!.Value))
            .ToArray();
        var errors = available.Select(item => item.Predicted - item.Row.Observed.BurnLiters).ToArray();
        var absolute = errors.Select(Math.Abs).Order().ToArray();
        var eligible = available.Where(item => adviceEligible(item.Row)).ToArray();
        var optimisticSafetyErrors = eligible.Count(item =>
            item.Predicted + item.Row.Scenario.ReserveLiters <= item.Row.Scenario.TankFuelLiters + Epsilon
            && item.Row.Observed.BurnLiters + item.Row.Scenario.ReserveLiters > item.Row.Scenario.TankFuelLiters + Epsilon);
        var unnecessaryStopCalls = eligible.Count(item =>
            item.Predicted + item.Row.Scenario.ReserveLiters > item.Row.Scenario.TankFuelLiters + Epsilon
            && item.Row.Observed.BurnLiters + item.Row.Scenario.ReserveLiters <= item.Row.Scenario.TankFuelLiters + Epsilon);

        output.WriteLine(FormattableString.Invariant(
            $"{label}: available {available.Length}/{outcomes.Count()}, eligible {eligible.Length}, signed bias {errors.Average():+0.00;-0.00;0.00} L, p50 abs {Percentile(absolute, 0.50d):F2} L, p95 abs {Percentile(absolute, 0.95d):F2} L, worst optimism {Math.Min(errors.Min(), 0d):F2} L, false-safe {optimisticSafetyErrors}/{eligible.Length}, unnecessary-stop {unnecessaryStopCalls}/{eligible.Length}"));
    }

    private static Scenario Generate(int index)
    {
        var random = new Random(unchecked(Seed + index * 104729));
        var durationSlot = index % 5;
        var duration = durationSlot == 4 ? 0 : TimedDurationsSeconds[durationSlot];
        var profileIndex = index / 5 % Profiles.Length;
        // Keep the stock car in fixed-lap, 45m and 2h races.
        var profile = Profiles[profileIndex == 3 && duration >= 14400 ? 2 : profileIndex];
        var control = index / 20 % 6 == 0;
        var leaderPhase = random.Next(2, 98) / 100d;
        var regime = control ? BurnRegime.Steady : (BurnRegime)(index / 120 % 4);
        var recentPace = profile.PaceSeconds * (control ? 1d : 1d + SignedVariation(random, 0.025d));
        var localPace = recentPace * (control ? 1d : 1d + SignedVariation(random, 0.032d));
        var remainingCrossings = random.Next(1, 10);
        if (duration > 0 && index / 20 % 7 == 1)
        {
            remainingCrossings = Math.Max(10, (int)(duration * (0.1d + random.NextDouble() * 0.3d) / recentPace));
        }

        var nearBoundary = duration != 0 && index / 20 % 3 != 1;
        var expiryOffset = nearBoundary ? NearLineOffsetsSeconds[index / 5 % NearLineOffsetsSeconds.Length] : recentPace * 0.37d;
        var seconds = duration == 0 ? 0d : Math.Max(0.01d, (remainingCrossings - leaderPhase) * recentPace + expiryOffset);
        var leaderLaps = duration == 0 ? 40 : Math.Max(3, (int)((duration - seconds) / recentPace));
        if (duration == 0)
        {
            // Match a published fixed-lap "remaining" message at a measured line crossing.
            leaderPhase = 0d;
        }

        var raceProgress = leaderLaps + leaderPhase;
        var localProgress = control || duration == 0 ? raceProgress : raceProgress - random.NextDouble() * 2.6d;
        var actualBurn = profile.BurnLiters * (control ? 1d : 1d + SignedVariation(random, 0.04d));
        var samples = control ? 10 : BurnSampleCounts[(index / 5 + index / 120) % BurnSampleCounts.Length];
        var accepted = Enumerable.Range(0, samples)
            .Select(_ => actualBurn * (control ? 1d : 1d + SignedVariation(random, 0.025d)))
            .ToArray();
        // Exact identity is separate from freshness. Prior laps can be more
        // economical or more aggressive than the current simulated stint.
        var historyBurn = profile.HistoryLow + (profile.HistoryHigh - profile.HistoryLow) * random.Next(0, 6) / 5d;
        var cap = (index / 5 % 4) switch { 0 => 0.55d, 1 => 0.8d, _ => 1d };
        var reserve = new[] { 0d, 0.4d, 1d, 2.5d }[index / 5 % 4];
        int? fixedTotal = duration == 0 ? leaderLaps + remainingCrossings : null;
        var scenario = new Scenario(
            index, profile, duration, fixedTotal, duration == 0 && index / 5 % 2 == 0 ? remainingCrossings : null,
            seconds, raceProgress, localProgress, recentPace, localPace, actualBurn, accepted,
            historyBurn, regime, cap, 0d, reserve, control, nearBoundary);

        // Deliberate near-miss tank states. The oracle is used for test case
        // selection only and is not an input to either production estimator.
        var requiredWithReserve = ObserveFinish(scenario).BurnLiters + reserve;
        var tankFuel = Math.Clamp(requiredWithReserve + FuelOffsetsLiters[index / 5 % FuelOffsetsLiters.Length],
            0.02d, scenario.EffectiveCapacityLiters);
        return scenario with { TankFuelLiters = tankFuel };
    }

    private static Observation ObserveFinish(Scenario scenario)
    {
        var localCrossings = FinishLineCrossings(scenario, scenario.LocalProgress, scenario.LocalPace);
        if (scenario.FixedTotal is { } fixedTotal)
        {
            var fixedFinish = localCrossings.First(crossing => crossing.CompletedLaps >= fixedTotal);
            return AtLocalFinish(scenario, fixedFinish);
        }

        return ObserveTimedFinish(scenario, localCrossings,
            FinishLineCrossings(scenario, scenario.LeaderProgress, scenario.ObservedLeaderPace));
    }

    private static Observation ObserveTimedFinish(
        Scenario scenario, IEnumerable<FinishLineCrossing> localCrossings, IEnumerable<FinishLineCrossing> opponentCrossings)
    {
        // The start-of-forecast leader can be passed. At a finish-line
        // crossing the other car has not yet reached its next lap number.
        // For simultaneous events, process the higher lap number first.
        using var local = localCrossings.GetEnumerator();
        using var opponent = opponentCrossings.GetEnumerator();
        var hasLocalCrossing = local.MoveNext();
        var hasOpponentCrossing = opponent.MoveNext();
        while (hasLocalCrossing && hasOpponentCrossing)
        {
            var localNext = local.Current;
            var opponentNext = opponent.Current;
            var gapSeconds = localNext.ElapsedSeconds - opponentNext.ElapsedSeconds;
            var localCrossesFirst = gapSeconds < -Epsilon
                || (Math.Abs(gapSeconds) <= Epsilon && localNext.CompletedLaps >= opponentNext.CompletedLaps);
            var crossing = localCrossesFirst ? localNext : opponentNext;
            var otherNext = localCrossesFirst ? opponentNext : localNext;

            if (crossing.ElapsedSeconds + Epsilon >= scenario.ClockRemaining
                && crossing.CompletedLaps >= otherNext.CompletedLaps)
            {
                // If the opponent wins, the queued local crossing is the
                // first local crossing at or after the checkered.
                return AtLocalFinish(scenario, localNext) with
                {
                    Checkered = new TimedCheckered(crossing.ElapsedSeconds, localCrossesFirst)
                };
            }

            if (localCrossesFirst)
            {
                hasLocalCrossing = local.MoveNext();
            }
            else
            {
                hasOpponentCrossing = opponent.MoveNext();
            }
        }

        throw new InvalidOperationException($"No simulated timed finish for {scenario.Label}.");
    }

    private static Observation AtLocalFinish(Scenario scenario, FinishLineCrossing finish)
    {
        return new Observation(
            finish.CompletedLaps - (int)Math.Floor(scenario.LocalProgress),
            finish.CompletedLaps - scenario.LocalProgress,
            finish.FuelUsedLiters);
    }

    private static IEnumerable<FinishLineCrossing> FinishLineCrossings(
        Scenario scenario,
        double initialProgress,
        double pace)
    {
        var completed = (int)Math.Floor(initialProgress);
        var fraction = 1d - (initialProgress - completed);
        var elapsed = 0d;
        var fuelUsed = 0d;
        foreach (var lap in FutureLaps(scenario, pace))
        {
            elapsed += lap.Seconds * fraction;
            fuelUsed += lap.FuelLiters * fraction;
            completed++;
            yield return new FinishLineCrossing(completed, elapsed, fuelUsed);

            fraction = 1d;
        }
    }

    private static IEnumerable<Lap> FutureLaps(Scenario scenario, double baselinePace)
    {
        for (var completed = 0; completed < 2400; completed++)
        {
            var drive = scenario.Regime switch
            {
                BurnRegime.SaveThenPush => completed < 2 ? -1d : 0.9d,
                BurnRegime.PushThenSave => completed < 2 ? 1d : -0.85d,
                BurnRegime.Restart => completed == 0 ? -1.8d : 0.85d,
                _ => 0d
            };

            // One common pace/load factor links both dimensions of each lap.
            var variation = scenario.HasExactPaceControl ? 0d : Math.Sin((scenario.Index + completed) * 0.6180339d) * 0.15d;
            var effort = drive + variation;
            yield return new Lap(
                baselinePace * (1d - 0.047d * effort),
                scenario.BaseBurnLiters * (1d + 0.13d * effort));
        }
    }

    private static Forecast Predict(Scenario scenario, bool includeExactHistory, ForecastPaceEvidence? pace = null)
    {
        var hasPublishedRaceLaps = scenario.PublishedRemainingLaps is not null;
        var snapshot = LiveTelemetrySnapshot.Empty;
        var context = new HistoricalSessionContext
        {
            Car = new HistoricalCarIdentity
            {
                CarPath = scenario.Profile.CarPath,
                DriverCarFuelMaxLiters = scenario.Profile.PhysicalCapacityLiters
            },
            Track = new HistoricalTrackIdentity { TrackName = scenario.Profile.TrackLayout },
            Session = new HistoricalSessionIdentity
            {
                SessionType = "Race",
                SessionLaps = scenario.FixedTotal?.ToString(CultureInfo.InvariantCulture) ?? "unlimited",
                SessionTime = scenario.DurationSeconds == 0 ? null : $"{scenario.DurationSeconds} sec"
            },
            Conditions = snapshot.Context.Conditions
        };
        var session = LiveSessionModel.Empty with
        {
            HasData = true,
            SessionType = "Race",
            SessionState = 4,
            SessionTimeRemainSeconds = scenario.DurationSeconds > 0 ? scenario.ClockRemaining : null,
            SessionTimeTotalSeconds = scenario.DurationSeconds > 0 ? scenario.DurationSeconds : null,
            SessionLapsTotal = scenario.FixedTotal,
            SessionLapsRemain = scenario.PublishedRemainingLaps
        };
        var raceProgress = LiveRaceProgressModel.Empty with
        {
            StrategyCarProgressLaps = scenario.LocalProgress,
            OverallLeaderProgressLaps = scenario.LeaderProgress,
            StrategyLapTimeSeconds = scenario.LocalPace,
            StrategyLapTimeSource = "rolling team pace",
            RaceLapsRemaining = scenario.PublishedRemainingLaps,
            RaceLapsRemainingSource = hasPublishedRaceLaps ? "session laps remain" : "unavailable"
        };
        var livePace = pace?.ObservedSeconds ?? scenario.ObservedLeaderPace * (scenario.PaceContaminated ? 1.23d : 1d);
        var paceSource = pace?.Source ?? "rolling overall leader pace";
        var projection = LiveRaceProjectionModel.Empty with
        {
            OverallLeaderPaceSeconds = livePace,
            OverallLeaderPaceSource = paceSource
        };
        var v1Fuel = LiveFuelSnapshot.Unavailable with { HasValidFuel = true, FuelLevelLiters = scenario.TankFuelLiters };
        if (scenario.AcceptedSamples.Count > 0)
        {
            v1Fuel = v1Fuel.WithMeasuredFuelPerLap(scenario.AcceptedSamples.TakeLast(3).Average());
        }

        var combo = HistoricalComboIdentity.From(context);
        var history = new HistoricalSessionAggregate();
        if (includeExactHistory)
        {
            history.FuelPerLapLiters.Add(scenario.HistoryBurnLiters);
        }

        var v1 = FuelStrategyCalculator.From(snapshot with
        {
            Context = context,
            Combo = combo,
            Models = snapshot.Models with
            {
                Session = session,
                RaceProgress = raceProgress,
                RaceProjection = projection,
                FuelPit = LiveFuelPitModel.Empty with { Fuel = v1Fuel }
            }
        }, new SessionHistoryLookupResult(combo, includeExactHistory ? history : null, BaselineAggregate: null));

        var budget = FuelV2LapBudgetStaging.Estimate(
            context, session, scenario.LocalProgress, scenario.LeaderProgress, null,
            livePace, paceSource,
            new LiveRaceLapBudgetOptions(PaceContaminated: scenario.PaceContaminated,
                CleanRacePaceSeconds: pace is null ? scenario.ObservedLeaderPace : pace.CleanSeconds,
                StrategyPaceSeconds: scenario.PaceContaminated ? null : scenario.LocalPace,
                StrategyPaceSource: "rolling team pace"));
        var historySeed = includeExactHistory
            ? FuelV2Scalar.From(scenario.HistoryBurnLiters, "synthetic exact history", FuelV2Confidence.Seeded,
                displayEligible: true, cleanBaselineEligible: false, burnBucketId: FuelV2BurnBucketId.HistoricalNormal,
                burnSource: FuelV2BurnSource.HistoricalNormal, sampleCount: 12, strategyEligible: true)
            : null;
        var windows = FuelV2FuelPerLapCalculator.FromAcceptedLaps(
            scenario.AcceptedSamples, new FuelV2FuelPerLapWindowOptions(HistoricalNormalSeed: historySeed));
        var selection = FuelV2RaceBurnEvidenceSelector.From(windows);
        var capacity = FuelV2EffectiveCapacityResolver.From(
            scenario.Profile.PhysicalCapacityLiters, scenario.DriverCapacityFraction, null, scenario.TankFuelLiters);
        var checkpoints = FuelV2FuelCheckpointCalculator.From(capacity,
            new FuelV2FuelCheckpointInputs(CurrentFuelLiters: scenario.TankFuelLiters));
        var feasibility = FuelV2BoundaryFeasibilityCalculator.FromLegacyCurrentFuelRequest(
            checkpoints, windows, budget.PrimaryLapsRemaining!.Value, scenario.ReserveLiters);
        double? v2Burn = null;
        if (selection.BurnBucketId is { } bucket)
        {
            var target = feasibility.Bucket(bucket).DesiredFuelLiters?.Value;
            AssertNear(budget.PrimaryLapsRemaining!.Value * selection.Burn!.Value!.Value + scenario.ReserveLiters, target, scenario);
            v2Burn = target - scenario.ReserveLiters;
        }

        return new Forecast(v1.RaceLapsRemaining, v1.FuelToFinishLiters,
            FuelStrategyCalculator.HasMeasuredRaceFuelNeed(v1),
            budget, v2Burn, budget.CanDriveFuelAdvice && selection.CanDriveAdvice && capacity.CanDriveFuelAdvice,
            capacity.EffectiveCapacityLiters!.Value, selection.State,
            v1.AdditionalFuelNeededLiters, v1.PlannedStopCount);
    }

    private static double SignedVariation(Random random, double scale) => (2d * random.NextDouble() - 1d) * scale;

    private static double Percentile(IReadOnlyList<double> sorted, double p) => sorted[(int)Math.Ceiling(sorted.Count * p) - 1];

    private static void AssertNear(double expected, double? actual, Scenario scenario)
    {
        Assert.True(actual is { } value && Math.Abs(expected - value) < Epsilon,
            FormattableString.Invariant($"{scenario.Label}: expected {expected:R}, got {actual:R}"));
    }

    private enum BurnRegime { Steady, SaveThenPush, PushThenSave, Restart }

    private sealed record CarProfile(string Name, string CarPath, string TrackLayout, double PaceSeconds, double BurnLiters,
        double PhysicalCapacityLiters, double HistoryLow, double HistoryHigh);

    private sealed record Scenario(int Index, CarProfile Profile, int DurationSeconds, int? FixedTotal,
        int? PublishedRemainingLaps, double ClockRemaining, double LeaderProgress, double LocalProgress,
        double ObservedLeaderPace, double LocalPace, double BaseBurnLiters, IReadOnlyList<double> AcceptedSamples,
        double HistoryBurnLiters, BurnRegime Regime, double DriverCapacityFraction,
        double TankFuelLiters, double ReserveLiters, bool HasExactPaceControl, bool FrameNearExpiryBoundary)
    {
        public bool PaceContaminated => Regime == BurnRegime.Restart;
        public double EffectiveCapacityLiters => Profile.PhysicalCapacityLiters * DriverCapacityFraction;
        public string Label => FormattableString.Invariant(
            $"seed {Seed}, case {Index}, {Profile.Name}, duration {DurationSeconds}, fixed {FixedTotal}, clock {ClockRemaining:F3}s, progress {LocalProgress:F3}/{LeaderProgress:F3}, pace {LocalPace:F3}/{ObservedLeaderPace:F3}s, burn {BaseBurnLiters:F3}, {Regime}, history seed={HistoryBurnLiters:F3} L/lap, laps={AcceptedSamples.Count}, tank={TankFuelLiters:F3}/{EffectiveCapacityLiters:F3} L, reserve={ReserveLiters:F2} L");
    }

    private sealed record Lap(double Seconds, double FuelLiters);
    private readonly record struct FinishLineCrossing(int CompletedLaps, double ElapsedSeconds, double FuelUsedLiters);
    private sealed record TimedCheckered(double ElapsedSeconds, bool LocalCarTookCheckered);
    private sealed record Observation(int Crossings, double EquivalentLaps, double BurnLiters, TimedCheckered? Checkered = null);
    private sealed record ForecastPaceEvidence(double ObservedSeconds, double? CleanSeconds, string Source);
    private sealed record Forecast(double? V1Laps, double? V1Burn, bool V1CanDriveAdvice,
        FuelV2LapBudgetProjection V2LapBudget, double? V2Burn, bool V2CanDriveAdvice,
        double EffectiveCapacityLiters, FuelV2RaceBurnEvidenceSelectionState V2BurnState,
        double? V1RefuelNeedLiters, int? V1PlannedStopCount);
    private sealed record Outcome(Scenario Scenario, Observation Observed, Forecast Forecast);

    private sealed record PairedOutcome(Scenario Scenario, Observation Observed, Forecast WithoutHistory, Forecast ExactHistory)
    {
        public Outcome WithHistory(bool useExactHistory) => new(Scenario, Observed, useExactHistory ? ExactHistory : WithoutHistory);
    }
}
