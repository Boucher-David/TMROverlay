using TmrOverlay.App.Overlays.FuelCalculator;
using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;
using Xunit.Abstractions;

namespace TmrOverlay.App.Tests.Fuel;

public sealed class FuelFullCourseCautionSweepTests(ITestOutputHelper output)
{
    private const int Green = 0x00000004;
    private const int Caution = 0x00004000;
    private const int CautionWaving = 0x00008000;
    private const int OneToGreen = 0x00000200;
    private const int PlayerCar = 10;
    private const int Checkered = 0x00000001;
    private const int FuelServiceSelected = 0x10;
    private const int FixedFinishLap = 40;
    private const int UnlimitedLaps = 32000;
    private const double RestartFraction = 0.12d;
    private static readonly DateTimeOffset Start = new(2026, 12, 13, 18, 0, 0, TimeSpan.Zero);
    private static readonly OvalProfile ShortOval = new(2.4d, 70d, 35d, 74d, 1.45d);
    private static readonly OvalProfile Daytona = new(4.02336d, 70d, 47d, 129d, 2.2d);

    [Fact]
    public void FullCourseYellow_RepeatedRestartsAreScoredAgainstGreenRunning()
    {
        var results = new List<RestartResult>();
        foreach (var race in Races())
        {
            int[] cautionLengths = race.LongRace ? [1, 3, 5, 8] : Enumerable.Range(1, 8).ToArray();
            foreach (var yellowLaps in cautionLengths)
            {
                double[] cautionBurns = race.LongRace ? [yellowLaps <= 3 ? 0.25d : 0.48d] : [0.25d, 0.48d];
                foreach (var yellowFuelFraction in cautionBurns)
                foreach (var observedGreenBeforeCaution in new[] { false, true })
                foreach (var lowTank in new[] { false, true })
                {
                    Replay(new Scenario(race, yellowLaps, yellowFuelFraction, observedGreenBeforeCaution, lowTank), results);
                }
            }
        }

        Assert.Equal(1024, results.Count); // 256 timelines, two restarts and two history modes each.
        Assert.Contains(results, result => result.NaiveYellowFalseFinish);
        Assert.Contains(results, result => !result.WouldRunShort);
        foreach (var group in results.GroupBy(result => (result.Scenario.Race.Name, result.WithHistory)))
        {
            output.WriteLine(
                $"{group.Key.Name} history={group.Key.WithHistory} restarts={group.Count()} "
                + $"short={group.Count(result => result.WouldRunShort)} naive-yellow-optimistic={group.Count(result => result.NaiveYellowFalseFinish)} "
                + $"v1-numeric={group.Count(result => result.V1Available)} v1-optimistic={group.Count(result => result.V1FalseFinish)} "
                + $"v1-covered-while-short={group.Count(result => result.V1FalseCovered)} v1-max-underestimate-L={WorstUnderforecast(group, result => result.V1Required):F2} "
                + $"v2-numeric={group.Count(result => result.V2Available)} v2-optimistic={group.Count(result => result.V2FalseFinish)} "
                + $"v2-max-underestimate-L={WorstUnderforecast(group, result => result.V2Required):F2} "
                + $"v2-budget-matches-crossings={group.Count(result => result.V2CorrectCrossings)} "
                + $"v2-budget-eligible-on-yellow={group.Count(result => result.V2LiveEligibleOnYellow)} "
                + $"v2-budget-eligible-on-restart={group.Count(result => result.V2LiveEligibleAtRestart)}");
        }

        var numericMisses = results.Where(result => result.V1FalseFinish || result.V2FalseFinish).Take(2);
        var coveredMisses = results.Where(result => result.V1FalseCovered && !result.WithHistory).Take(2);
        foreach (var result in numericMisses.Concat(coveredMisses))
        {
            var scenario = result.Scenario;
            output.WriteLine($"{scenario.Race.Name}, {scenario.YellowLaps} caution laps at {scenario.YellowFuelFraction:P0} of green burn, "
                + $"restart {result.Restart}, pre-yellow green evidence={scenario.ObservedGreenBeforeCaution}, history={result.WithHistory}, "
                + $"tank={result.Tank:F3} L, green requirement={result.GreenRequired:F3} L, "
                + $"V1={result.V1Required:F3} L, V2={result.V2Required:F3} L, "
                + $"green shortfall={result.GreenRequired - result.Tank:F3} L, V1 displayed Covered={result.V1FalseCovered}");
        }
    }

    [Theory]
    [InlineData(2, 40)]
    [InlineData(0, 59)]
    [InlineData(4, 80)]
    public void DaytonaStyle_Full200LapReplayWithTwentyCautions(int constantCautionLaps, int expectedYellowLaps)
    {
        const int cautions = 20;
        const double yellowFuelFraction = 0.35d;
        var race = new RacePlan("Daytona-style", null, FirstCautionTime: 0d, FirstCautionLap: 0,
            LongRace: false, MidRace: false, RaceLaps: 200, Profile: Daytona);
        var yellowFuel = Daytona.GreenBurn * yellowFuelFraction;
        var replay = new OvalReplay(race, seededLaps: 0, Daytona.TankCapacity, yellowFuel);
        replay.Begin();
        var results = new List<RestartResult>();
        var yellowLaps = 0;
        var greenLaps = 0;
        var refuels = 0;
        var fuelAdded = 0d;

        void DriveUntil(int completedTarget)
        {
            while (replay.Completed < completedTarget)
            {
                if (replay.Fuel < 12d)
                {
                    var prior = replay.Store.Snapshot().FuelPerLapWindow.CleanSamples;
                    fuelAdded += replay.Refuel();
                    refuels++;
                    Assert.Equal(prior, replay.Store.Snapshot().FuelPerLapWindow.CleanSamples);
                }
                else
                {
                    replay.Lap(Daytona.GreenSeconds, Daytona.GreenBurn, Green, Green);
                    greenLaps++;
                }
            }
        }

        for (var caution = 0; caution < cautions; caution++)
        {
            DriveUntil(5 + 9 * caution);
            var cautionLaps = constantCautionLaps == 0 ? 2 + (caution % 3) : constantCautionLaps;
            var before = replay.Store.Snapshot();
            var fuelBefore = replay.Fuel;
            AssertNear(Daytona.GreenBurn, before.FuelPerLapWindow.Last?.FuelPerLapLiters);
            for (var lap = 0; lap < cautionLaps; lap++)
            {
                var finalYellowFlags = Caution | (lap == cautionLaps - 1 ? OneToGreen : 0);
                replay.Lap(Daytona.YellowSeconds, yellowFuel, CautionWaving, finalYellowFlags);
                yellowLaps++;
            }
            var yellow = replay.Store.Snapshot();
            var restarted = replay.ResumeGreen(yellowFuel);
            AssertNear(fuelBefore - (cautionLaps + RestartFraction) * yellowFuel, restarted.Fuel.FuelLevelLiters);
            Assert.Equal(before.FuelPerLapWindow.CleanSamples, restarted.FuelPerLapWindow.CleanSamples);
            var need = GreenRequirement(race, replay.Completed, replay.Time);
            var scenario = new Scenario(race, cautionLaps, yellowFuelFraction, ObservedGreenBeforeCaution: true, LowTank: false);
            foreach (var withHistory in new[] { false, true })
            {
                results.Add(Score(scenario, caution + 1, withHistory, restarted, yellow, need, yellowFuel, replay.Fuel));
            }
            Assert.Equal(before.FuelPerLapWindow.CleanSamples, replay.FinishRestartLap().FuelPerLapWindow.CleanSamples);
        }

        DriveUntil(race.RaceLaps);
        var finished = replay.Finish();
        var restartLapBurn = RestartFraction * yellowFuel + (1d - RestartFraction) * Daytona.GreenBurn;
        var expectedBurn = (greenLaps + refuels) * Daytona.GreenBurn + yellowLaps * yellowFuel + cautions * restartLapBurn;
        Assert.Equal(race.RaceLaps, replay.Completed);
        Assert.Equal(expectedYellowLaps, yellowLaps);
        Assert.Equal(race.RaceLaps, greenLaps + cautions + yellowLaps + refuels);
        Assert.True(refuels > 0);
        AssertNear(Daytona.TankCapacity + fuelAdded - expectedBurn, finished.Fuel.FuelLevelLiters);
        Assert.Equal(0, FuelV2LiveSnapshotComposer.From(finished).LapBudget.PrimaryLapsRemaining);
        Assert.Equal(40, results.Count);
        Assert.All(results, result =>
        {
            Assert.True(result.V2CorrectCrossings);
            Assert.False(result.V1FalseFinish);
            Assert.False(result.V1FalseCovered);
            Assert.False(result.V2FalseFinish);
        });

        output.WriteLine($"200 laps, {cautions} cautions, {yellowLaps} full yellow laps, {cautions} mixed restart laps, "
            + $"{greenLaps} green laps and {refuels} green pit laps. Delivered {fuelAdded:F2} L, "
            + $"burned {expectedBurn:F2} L and finished with {replay.Fuel:F2} L. "
            + $"Forty paired restart forecasts matched fixed laps remaining. Naive yellow-rate optimism in "
            + $"{results.Count(result => result.NaiveYellowFalseFinish)} paired restart evaluations.");
    }

    private static IEnumerable<RacePlan> Races()
    {
        yield return new RacePlan("fixed", null, 600d, 20, LongRace: false, MidRace: false);
        yield return new RacePlan("timed-short", 1820d, 600d, 20, LongRace: false, MidRace: false);
        foreach (var hours in new[] { 4, 6, 12, 24 })
        {
            var finish = TimeSpan.FromHours(hours).TotalSeconds;
            var mid = finish / 2d;
            var late = finish - 1220d;
            yield return new RacePlan($"timed-{hours}h-mid", finish, mid, (int)(mid / 39d), LongRace: true, MidRace: true);
            yield return new RacePlan($"timed-{hours}h-late", finish, late, (int)(late / 39d), LongRace: true, MidRace: false);
        }
    }

    private static double WorstUnderforecast(IEnumerable<RestartResult> results, Func<RestartResult, double?> forecast) =>
        results.Max(result => forecast(result) is { } value ? Math.Max(0d, result.GreenRequired - value) : 0d);

    private static void Replay(Scenario scenario, List<RestartResult> results)
    {
        var race = scenario.Race;
        var oval = race.Course;
        var yellowFuel = oval.GreenBurn * scenario.YellowFuelFraction;
        var ahead = GreenRequirement(race, race.FirstCautionLap + scenario.YellowLaps,
            race.FirstCautionTime + (scenario.YellowLaps + RestartFraction) * oval.YellowSeconds);
        var firstRestartFuel = race.MidRace
            ? scenario.LowTank ? 33d : 55d
            : ahead.FuelLiters * (scenario.LowTank ? 0.70d : 1.10d);
        var fuelAtFirstCaution = firstRestartFuel + (scenario.YellowLaps + RestartFraction) * yellowFuel;
        var seededLaps = scenario.ObservedGreenBeforeCaution ? 4 : 0;
        var replay = new OvalReplay(race, seededLaps, fuelAtFirstCaution + seededLaps * oval.GreenBurn, yellowFuel);
        if (seededLaps > 0)
        {
            replay.Prime();
            for (var lap = 0; lap < seededLaps; lap++)
            {
                replay.Lap(oval.GreenSeconds, oval.GreenBurn, Green, Green);
            }
        }

        for (var restart = 1; restart <= 2; restart++)
        {
            var beforeYellow = replay.Store.Snapshot();
            var tankBeforeYellow = replay.Fuel;
            var cautionLaps = restart == 1 ? scenario.YellowLaps : Math.Min(3, scenario.YellowLaps);
            var acceptedBefore = beforeYellow.FuelPerLapWindow.CleanSamples;
            var rollingBefore = beforeYellow.Models.RaceProjection.OverallLeaderPaceSource;
            for (var lap = 0; lap < cautionLaps; lap++)
            {
                var lateFlags = Caution | (lap == cautionLaps - 1 ? OneToGreen : 0);
                replay.Lap(oval.YellowSeconds, yellowFuel, CautionWaving, lateFlags);
                var yellow = replay.Store.Snapshot();
                AssertNear(tankBeforeYellow - (lap + 1) * yellowFuel, yellow.Fuel.FuelLevelLiters);
                Assert.Equal(acceptedBefore, yellow.FuelPerLapWindow.CleanSamples);
                Assert.Equal(rollingBefore, yellow.Models.RaceProjection.OverallLeaderPaceSource);
            }

            var lateYellow = replay.Store.Snapshot();
            var restarted = replay.ResumeGreen(yellowFuel);
            AssertNear(tankBeforeYellow - (cautionLaps + RestartFraction) * yellowFuel, restarted.Fuel.FuelLevelLiters);
            Assert.Equal(acceptedBefore, restarted.FuelPerLapWindow.CleanSamples);
            Assert.Equal(rollingBefore, restarted.Models.RaceProjection.OverallLeaderPaceSource);
            var actual = GreenRequirement(race, replay.Completed, replay.Time);
            foreach (var withHistory in new[] { false, true })
            {
                results.Add(Score(scenario, restart, withHistory, restarted, lateYellow, actual, yellowFuel, replay.Fuel));
            }

            var mixed = replay.FinishRestartLap();
            Assert.Equal(acceptedBefore, mixed.FuelPerLapWindow.CleanSamples);
            Assert.Equal(rollingBefore, mixed.Models.RaceProjection.OverallLeaderPaceSource);
            replay.Lap(oval.GreenSeconds, oval.GreenBurn, Green, Green);
            var next = replay.Store.Snapshot();
            Assert.Equal(acceptedBefore.Count + 1, next.FuelPerLapWindow.AcceptedSampleCount);
            AssertNear(oval.GreenBurn, next.FuelPerLapWindow.CleanSamples[^1].FuelPerLapLiters);
            AssertNear(oval.GreenSeconds, next.FuelPerLapWindow.CleanSamples[^1].ElapsedSeconds);
            Assert.DoesNotContain(LiveRaceLapBudgetStateFlag.PaceContaminated,
                FuelV2LiveSnapshotComposer.From(next).LapBudget.StateFlags);
            if (restart == 1)
            {
                for (var lap = 0; lap < 3; lap++)
                {
                    replay.Lap(oval.GreenSeconds, oval.GreenBurn, Green, Green);
                }
            }
            AssertNear(oval.GreenSeconds, replay.Store.Snapshot().Models.RaceProjection.OverallLeaderPaceSeconds);
        }
    }

    private static RestartResult Score(Scenario scenario, int restart, bool withHistory,
        LiveTelemetrySnapshot snapshot, LiveTelemetrySnapshot yellow, GreenFinish actual, double yellowFuel, double tank)
    {
        // Reuse the same scoped baseline in both strategy versions. Disk lookup and cross-layout
        // rejection are exercised separately by the history-reader and synthetic pit timeline tests.
        var history = SessionHistoryLookupResult.Empty(snapshot.Combo);
        var greenBurn = scenario.Race.Course.GreenBurn;
        FuelV2Scalar? seed = null;
        if (withHistory)
        {
            history = history with
            {
                UserAggregate = new HistoricalSessionAggregate
                {
                    FuelPerLapLiters = new RunningHistoricalMetric { SampleCount = 12, Mean = greenBurn }
                }
            };
            seed = FuelV2Scalar.From(greenBurn, "injected exact-combo normal history", FuelV2Confidence.Seeded,
                burnBucketId: FuelV2BurnBucketId.HistoricalNormal, burnSource: FuelV2BurnSource.HistoricalNormal,
                sampleCount: 12, strategyEligible: true);
        }

        var legacy = FuelStrategyCalculator.From(snapshot, history);
        var live = FuelV2LiveSnapshotComposer.From(snapshot);
        var composed = FuelV2LiveSnapshotComposer.From(snapshot, new FuelV2LiveSnapshotOptions(HistoricalNormalSeed: seed));
        var burn = FuelV2RaceBurnEvidenceSelector.From(composed.BurnWindows).Burn?.Value;
        var remaining = composed.LapBudget.PrimaryLapsRemaining;
        var v2Required = remaining * burn; // Numeric staging only. The live V2 presenter withholds recommendations.
        AssertNear(tank, live.FuelCheckpoints.Current?.Liters);
        if (snapshot.FuelPerLapWindow.AcceptedSampleCount > 0)
        {
            AssertNear(greenBurn, legacy.FuelPerLapLiters);
            AssertNear(greenBurn, live.BurnWindows.Last?.Value);
            Assert.Equal(actual.Crossings, remaining);
        }
        else
        {
            Assert.Null(live.BurnWindows.Last);
            if (withHistory)
            {
                Assert.Equal("user history", legacy.FuelPerLapSource);
                AssertNear(greenBurn, burn);
            }
            else
            {
                Assert.Null(legacy.FuelToFinishLiters);
                Assert.Null(v2Required);
            }
        }

        AssertNoRecommendation(yellow);
        AssertNoRecommendation(snapshot);
        var v2YellowBudget = FuelV2LiveSnapshotComposer.From(yellow).LapBudget;
        Assert.Contains(LiveRaceLapBudgetStateFlag.PaceContaminated, v2YellowBudget.StateFlags);
        Assert.Contains(LiveRaceLapBudgetStateFlag.PaceContaminated, live.LapBudget.StateFlags);
        var explicitCautionBudget = FuelV2LiveSnapshotComposer.From(yellow, new FuelV2LiveSnapshotOptions(
            LapBudgetOptions: new LiveRaceLapBudgetOptions(PaceContaminated: true,
                CleanRacePaceSeconds: yellow.Models.RaceProjection.OverallLeaderPaceSeconds))).LapBudget;
        Assert.Contains(LiveRaceLapBudgetStateFlag.PaceContaminated, explicitCautionBudget.StateFlags);
        if (scenario.Race.TimedFinishSeconds is not null)
        {
            Assert.False(explicitCautionBudget.CanDriveFuelAdvice);
            Assert.False(v2YellowBudget.CanDriveFuelAdvice);
            Assert.False(live.LapBudget.CanDriveFuelAdvice);
            if (snapshot.Models.RaceProjection.OverallLeaderPaceSeconds is null)
            {
                Assert.Null(v2YellowBudget.PrimaryLapsRemaining);
                Assert.Null(live.LapBudget.PrimaryLapsRemaining);
                Assert.Null(v2Required);
                Assert.Equal(LiveRaceLapBudgetSource.TimedWaitingForCleanPace, live.LapBudget.ActionableSource);
            }
        }
        var v1 = FuelCalculatorViewModel.From(legacy, history, showAdvice: true, unitSystem: "Metric", maximumRows: 8);
        var need = v1.MetricSections.SelectMany(section => section.Rows).SelectMany(row => row.Segments)
            .SingleOrDefault(segment => segment.Label == "Need");
        var wouldRunShort = tank + 0.000001d < actual.FuelLiters;
        return new RestartResult(scenario, restart, withHistory, tank, actual.FuelLiters,
            legacy.FuelToFinishLiters, v2Required, wouldRunShort,
            NaiveYellowFalseFinish: wouldRunShort && actual.GreenLapEquivalents * yellowFuel <= tank,
            V1Available: legacy.FuelToFinishLiters is not null,
            V1FalseFinish: wouldRunShort && legacy.FuelToFinishLiters <= tank,
            V1FalseCovered: wouldRunShort && need?.Value == "Covered",
            V2Available: v2Required is not null,
            V2FalseFinish: wouldRunShort && v2Required <= tank,
            V2CorrectCrossings: remaining == actual.Crossings,
            V2LiveEligibleOnYellow: v2YellowBudget.CanDriveFuelAdvice,
            V2LiveEligibleAtRestart: live.LapBudget.CanDriveFuelAdvice);
    }

    private static void AssertNoRecommendation(LiveTelemetrySnapshot snapshot)
    {
        var overlay = FuelV2OverlayViewModel.From(snapshot, "Metric", snapshot.LastUpdatedAtUtc!.Value).Overlay;
        Assert.DoesNotContain(overlay.Rows.SelectMany(row => row.Segments),
            segment => segment.Label is "Need" or "Add" or "Stops" or "Save" or "Target");
    }

    // The oracle starts at the observed restart and advances crossings until the lap target or clock.
    // It never grants future yellow laps, caution extensions, wave-arounds or overtime.
    private static GreenFinish GreenRequirement(RacePlan race, int lapsCompleted, double restartTime)
    {
        var crossings = race.RaceLaps - lapsCompleted;
        if (race.TimedFinishSeconds is { } expires)
        {
            crossings = 1;
            var nextCrossingTime = restartTime + (1d - RestartFraction) * race.Course.GreenSeconds;
            while (nextCrossingTime < expires)
            {
                nextCrossingTime += race.Course.GreenSeconds;
                crossings++;
            }
        }
        return new GreenFinish(crossings, crossings - RestartFraction, race.Course.GreenBurn);
    }

    private static void AssertNear(double expected, double? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected, actual.Value, precision: 6);
    }

    private sealed class OvalReplay
    {
        private readonly RacePlan _race;
        private readonly OvalProfile _course;
        private readonly double _yellowFuel;
        private double? _previousLapTime;

        internal OvalReplay(RacePlan race, int seededLaps, double startFuel, double yellowFuel)
        {
            _race = race;
            _course = race.Course;
            _yellowFuel = yellowFuel;
            Completed = race.FirstCautionLap - seededLaps;
            Time = race.FirstCautionTime - seededLaps * _course.GreenSeconds;
            Fuel = startFuel;
            Store.MarkCollectionStarted("synthetic-oval-caution", Start);
            Store.ApplySessionInfo(FormattableString.Invariant($$"""
WeekendInfo:
 EventType: Race
 TrackName: stock-car-oval
 TrackDisplayName: Synthetic oval
 TrackConfigName: Full
 TrackLength: {{_course.TrackLengthKm}} km
 TrackType: oval
DriverInfo:
 DriverCarIdx: {{PlayerCar}}
 DriverCarFuelMaxLtr: {{_course.TankCapacity}}
 DriverCarMaxFuelPct: 1.0
 DriverCarFuelKgPerLtr: 0.75
 Drivers:
 - CarIdx: {{PlayerCar}}
   CarPath: synthetic-stock-car
   CarNumber: "10"
   CarClassID: 1
   IsSpectator: 0
SessionInfo:
 CurrentSessionNum: 0
 Sessions:
 - SessionNum: 0
   SessionType: Race
   SessionTime: {{(race.TimedFinishSeconds is { } seconds ? FormattableString.Invariant($"{seconds} sec") : "unlimited")}}
   SessionLaps: {{(race.TimedFinishSeconds is not null ? "unlimited" : race.RaceLaps.ToString(System.Globalization.CultureInfo.InvariantCulture))}}
"""));
        }

        internal LiveTelemetryStore Store { get; } = new();
        internal int Completed { get; private set; }
        internal double Fuel { get; private set; }
        internal double Time { get; private set; }

        internal void Begin() => Publish(Time, Completed, 0d, Fuel, Green);

        internal LiveTelemetrySnapshot Finish() => Publish(Time + 1d / 60d, Completed, 0.001d, Fuel, Checkered, sessionState: 5);

        internal void Prime()
        {
            Publish(Time - 1d, Completed - 1, 0.98d, Fuel + 0.02d * _course.GreenBurn, Green);
            _previousLapTime = _course.GreenSeconds;
            Publish(Time, Completed, 0d, Fuel, Green);
        }

        internal void Lap(double seconds, double burn, int openingFlags, int closingFlags)
        {
            Publish(Time + 0.50d * seconds, Completed, 0.50d, Fuel - 0.50d * burn, openingFlags);
            Publish(Time + 0.98d * seconds, Completed, 0.98d, Fuel - 0.98d * burn, closingFlags);
            Cross(seconds, burn, seconds, closingFlags);
        }

        internal LiveTelemetrySnapshot ResumeGreen(double yellowFuel)
        {
            var restartTime = RestartFraction * _course.YellowSeconds;
            var restartBurn = RestartFraction * yellowFuel;
            Publish(Time + restartTime / 2d, Completed, RestartFraction / 2d, Fuel - restartBurn / 2d, Caution | OneToGreen);
            Time += restartTime;
            Fuel -= restartBurn;
            return Publish(Time, Completed, RestartFraction, Fuel, Green);
        }

        internal LiveTelemetrySnapshot FinishRestartLap()
        {
            Publish(Time + (0.98d - RestartFraction) * _course.GreenSeconds, Completed, 0.98d,
                Fuel - (0.98d - RestartFraction) * _course.GreenBurn, Green);
            var greenRemainder = (1d - RestartFraction) * _course.GreenSeconds;
            return Cross(greenRemainder, (1d - RestartFraction) * _course.GreenBurn,
                RestartFraction * _course.YellowSeconds + greenRemainder, Green);
        }

        internal double Refuel()
        {
            const double pitEntry = 0.80d;
            const double stall = 0.90d;
            const double fillRateLitersPerSecond = 2d;
            var tankAtStall = Fuel - stall * _course.GreenBurn;
            var fuelAdded = _course.TankCapacity - tankAtStall;
            var stallStart = Time + stall * _course.GreenSeconds + 8d;
            var stationary = fuelAdded / fillRateLitersPerSecond;
            Publish(Time + pitEntry * _course.GreenSeconds, Completed, pitEntry, Fuel - pitEntry * _course.GreenBurn,
                Green, onPitRoad: true, selectedFuel: fuelAdded);
            Publish(stallStart, Completed, stall, tankAtStall, Green,
                onPitRoad: true, inStall: true, selectedFuel: fuelAdded);
            Publish(stallStart + stationary / 2d, Completed, stall, tankAtStall + fuelAdded / 2d, Green,
                onPitRoad: true, inStall: true, selectedFuel: fuelAdded);
            Publish(stallStart + stationary, Completed, stall, _course.TankCapacity, Green,
                onPitRoad: true, inStall: true);
            var serviceExtraTime = stationary + 16d;
            Publish(Time + 0.98d * _course.GreenSeconds + serviceExtraTime, Completed, 0.98d,
                Fuel + fuelAdded - 0.98d * _course.GreenBurn, Green);
            var lapSeconds = _course.GreenSeconds + serviceExtraTime;
            Cross(lapSeconds, _course.GreenBurn - fuelAdded, lapSeconds, Green);
            return fuelAdded;
        }

        private LiveTelemetrySnapshot Cross(double seconds, double burn, double fullLapSeconds, int flags)
        {
            Completed++;
            Time += seconds;
            Fuel -= burn;
            _previousLapTime = fullLapSeconds;
            return Publish(Time, Completed, 0d, Fuel, flags);
        }

        private LiveTelemetrySnapshot Publish(double time, int completed, double distance, double fuel, int flags,
            int sessionState = 4, bool onPitRoad = false, bool inStall = false, double selectedFuel = 0d)
        {
            Assert.InRange(fuel, 0d, _course.TankCapacity + 0.000001d);
            var green = flags == Green;
            var pace = green ? _course.GreenSeconds : _course.YellowSeconds;
            var fuelPerLap = green ? _course.GreenBurn : _yellowFuel;
            var timed = _race.TimedFinishSeconds is not null;
            Store.RecordFrame(new HistoricalTelemetrySample(
                CapturedAtUtc: Start.AddSeconds(time), SessionTime: time, SessionTick: (int)Math.Round(time * 60d),
                SessionInfoUpdate: 1, IsOnTrack: true, IsInGarage: false, OnPitRoad: onPitRoad,
                PitstopActive: inStall && selectedFuel > 0d, PlayerCarInPitStall: inStall,
                FuelLevelLiters: fuel, FuelLevelPercent: fuel / _course.TankCapacity,
                FuelUsePerHourKg: inStall ? 0d : fuelPerLap * 0.75d * 3600d / pace,
                SpeedMetersPerSecond: inStall ? 0d : onPitRoad ? 20d : _course.TrackLengthKm * 1000d / pace,
                Lap: completed + 1, LapCompleted: completed, LapDistPct: distance,
                LapLastLapTimeSeconds: _previousLapTime, LapBestLapTimeSeconds: null,
                AirTempC: 20d, TrackTempCrewC: 26d, TrackWetness: 1, WeatherDeclaredWet: false, PlayerTireCompound: 0,
                SessionTimeRemain: _race.TimedFinishSeconds - time,
                SessionTimeTotal: _race.TimedFinishSeconds,
                SessionLapsRemainEx: timed ? UnlimitedLaps : _race.RaceLaps - completed,
                SessionLapsTotal: timed ? UnlimitedLaps : _race.RaceLaps,
                SessionState: sessionState, SessionFlags: flags,
                PlayerCarIdx: PlayerCar, RawCamCarIdx: PlayerCar, FocusCarIdx: PlayerCar,
                FocusLapCompleted: completed, FocusLapDistPct: distance,
                TeamLapCompleted: completed, TeamLapDistPct: distance, TeamLastLapTimeSeconds: _previousLapTime,
                LeaderCarIdx: PlayerCar, LeaderLapCompleted: completed, LeaderLapDistPct: distance,
                LeaderLastLapTimeSeconds: _previousLapTime, PlayerTrackSurface: inStall ? 1 : onPitRoad ? 2 : 3,
                PitServiceFlags: selectedFuel > 0d ? FuelServiceSelected : 0,
                PitServiceFuelLiters: selectedFuel, IsOnTrackCar: true));
            return Store.Snapshot();
        }
    }

    private sealed record RacePlan(string Name, double? TimedFinishSeconds, double FirstCautionTime,
        int FirstCautionLap, bool LongRace, bool MidRace, int RaceLaps = FixedFinishLap, OvalProfile? Profile = null)
    {
        internal OvalProfile Course => Profile ?? ShortOval;
    }

    private sealed record OvalProfile(double TrackLengthKm, double TankCapacity, double GreenSeconds,
        double YellowSeconds, double GreenBurn);

    private sealed record Scenario(RacePlan Race, int YellowLaps, double YellowFuelFraction,
        bool ObservedGreenBeforeCaution, bool LowTank);

    private sealed record GreenFinish(int Crossings, double GreenLapEquivalents, double GreenFuelPerLap)
    {
        internal double FuelLiters => GreenLapEquivalents * GreenFuelPerLap;
    }

    private sealed record RestartResult(Scenario Scenario, int Restart, bool WithHistory,
        double Tank, double GreenRequired, double? V1Required, double? V2Required, bool WouldRunShort,
        bool NaiveYellowFalseFinish, bool V1Available, bool V1FalseFinish, bool V1FalseCovered, bool V2Available, bool V2FalseFinish,
        bool V2CorrectCrossings, bool V2LiveEligibleOnYellow, bool V2LiveEligibleAtRestart);
}
