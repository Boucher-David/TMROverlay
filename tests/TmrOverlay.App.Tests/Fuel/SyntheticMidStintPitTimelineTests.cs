using System.Globalization;
using TmrOverlay.App.Overlays.BrowserSources;
using TmrOverlay.App.Overlays.FuelCalculator;
using TmrOverlay.App.Tests.Fuel.V2;
using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using TmrOverlay.Core.PitService;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;
using Xunit.Abstractions;

namespace TmrOverlay.App.Tests.Fuel;

public sealed partial class SyntheticMidStintPitTimelineTests(
    SyntheticMidStintPitTimelineTests.PitHistoryFixture history,
    ITestOutputHelper output)
    : IClassFixture<SyntheticMidStintPitTimelineTests.PitHistoryFixture>
{
    private const int Player = 36;
    private const int OtherCar = 0;
    private const int FuelFlag = 0x10;
    private const int AllFourTires = 0x0f;
    private static readonly DateTimeOffset Start = new(2026, 12, 13, 19, 50, 0, TimeSpan.Zero);

    // Parameters outside the BMW's observed tank and fill rate are synthetic,
    // including restriction, burn, pit transit and service timing.
    private static readonly CarTrackProfile[] Profiles =
    [
        new("bmw-m2", "lime-rock-classic", 1, 90, 2.41, 64, 0.62, 1.50, 15),
        new("mx-5", "summit-point", 2, 45, 3.22, 84, 1.28, 1.50, 16),
        new("tcr", "watkins-glen", 3, 100, 5.47, 115, 2.9, 2.50, 20),
        new("gt3", "spa", 4, 120, 7.00, 139, 4.6, 2.68, 34),
        new("gtp", "daytona-road", 5, 90, 5.73, 98, 3.4, 2.40, 25),
        new("stock-car", "charlotte-oval", 6, 70, 2.41, 31, 2.1, 2.35, 14),
    ];

    public static TheoryData<string, string, int, int, bool> PitCases()
    {
        var cases = new TheoryData<string, string, int, int, bool>();
        foreach (var car in Profiles)
        foreach (var stop in Enum.GetValues<StopKind>())
        for (var duration = 0; duration < 3; duration++)
        for (var variant = 0; variant < 4; variant++)
        {
            cases.Add(car.Car, stop.ToString(), duration, variant, false);
            cases.Add(car.Car, stop.ToString(), duration, variant, true);
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(PitCases))]
    public void MidStintStop_PreservesTankAndBurnSeparatelyFromServiceSelection(
        string car,
        string stop,
        int durationBand,
        int variant,
        bool exactHistory)
    {
        RunPitTimeline(car, stop, durationBand, variant, exactHistory, checkpoint: null);
    }

    [Theory]
    [MemberData(nameof(FuelEnduranceCheckpoint.Cases), MemberType = typeof(FuelEnduranceCheckpoint))]
    public void EnduranceStop_HoldsLocalPitMeasurementAcrossRacePhases(int hours, string phase)
    {
        var results = new List<PitPhaseEvidence>();
        foreach (var (profile, profileIndex) in Profiles.Select((profile, index) => (profile, index)))
        foreach (var kind in Enum.GetValues<StopKind>())
        {
            // Rotate the already covered duration/capacity variants. Each empty/history
            // pair sees the same stop on the same deterministic timeline.
            var band = (profileIndex + (int)kind + hours) % 3;
            var variant = (profileIndex + (int)kind + hours / 2) % 4;
            var checkpoint = FuelEnduranceCheckpoint.At(hours, phase, profile.LapSeconds);
            var baseline = RunPitTimeline(profile.Car, kind.ToString(), band, variant, false, checkpoint);
            var withHistory = RunPitTimeline(profile.Car, kind.ToString(), band, variant, true, checkpoint);
            Assert.Equal(baseline, withHistory);
            results.Add(baseline);
        }

        output.WriteLine(
            $"Pit phase {hours}h {phase}, 48 distinct bounded stops / 96 paired runs; "
            + $"modeled laps remaining before pit {results.Min(item => item.BeforeLaps)}..{results.Max(item => item.BeforeLaps)}, "
            + $"after the first clean post-stop lap {results.Min(item => item.AfterLaps)}..{results.Max(item => item.AfterLaps)}; "
            + "empty and exact-history runs agreed on live lap budgets, tank, completed-lap burn, and pit state.");
    }

    private PitPhaseEvidence RunPitTimeline(
        string car, string stop, int durationBand, int variant, bool exactHistory, FuelEnduranceCheckpoint? checkpoint)
    {
        var profile = Profiles.Single(candidate => candidate.Car == car);
        var kind = Enum.Parse<StopKind>(stop);
        var run = new PitTimeline(profile, kind, durationBand, variant);
        var store = new LiveTelemetryStore();
        var phaseLabel = checkpoint is null ? "fixed" : $"{checkpoint.Hours}h-{checkpoint.Phase}";
        var lapOffset = checkpoint?.CompletedLaps - 5 ?? 0;
        store.MarkCollectionStarted($"synthetic-mid-stint-{car}-{stop}-{durationBand}-{variant}-{phaseLabel}",
            Start.AddSeconds(checkpoint?.ElapsedSeconds ?? 0));
        store.ApplySessionInfo(SessionYaml(profile, run.CapacityFactor, checkpoint));

        // Same mapper as FuelV2CaptureRecorder. Keep this downstream of the
        // production store so it observes classified pit state and local fuel.
        var tracker = new PitServiceStationaryServiceTracker();
        var stationaryObservations = new List<PitServiceStationaryServiceObservation>();
        var settings = new ApplicationSettings();
        settings.GetOrAddOverlay("fuel-calculator", 900, 750).Enabled = true;
        settings.GetOrAddOverlay("pit-service", 900, 750).Enabled = true;
        var historyQuery = history.V1Query(exactHistory);
        var burnHistory = historyQuery.Lookup(store.Snapshot().Combo);
        var v1 = new BrowserOverlayModelFactory(historyQuery, fuelV2OverlayOptions: new FuelV2OverlayOptions(false));
        var v2 = new BrowserOverlayModelFactory(historyQuery, fuelV2OverlayOptions: new FuelV2OverlayOptions(true),
            fuelV2NormalHistoryQueryService: exactHistory ? history.V2Query : null);

        LiveTelemetrySnapshot Publish(HistoricalTelemetrySample sample)
        {
            if (checkpoint is not null)
            {
                sample = AtEnduranceCheckpoint(sample, checkpoint, lapOffset);
            }
            store.RecordFrame(sample);
            var snapshot = store.Snapshot();
            var observation = tracker.Track(PitServiceObservationFrame.From(
                sample.CapturedAtUtc, snapshot.Models.PitService, snapshot.Fuel.FuelLevelLiters, sample.SessionTime));
            if (observation is not null)
            {
                stationaryObservations.Add(observation);
            }

            return snapshot;
        }

        Publish(DrivingFrame(profile, 0, 5, 0.99, run.StartingTank + 0.01 * run.FirstLapBurn));
        var beforeCleanLap = Publish(DrivingFrame(profile, 1, 6, 0, run.StartingTank));
        Assert.Equal(exactHistory, burnHistory.HasAnyData);
        Assert.Empty(beforeCleanLap.FuelPerLapWindow.CleanSamples);
        var initialStrategy = FuelStrategyCalculator.From(beforeCleanLap, burnHistory);
        if (exactHistory)
        {
            AssertNear(HistoryBurn(profile), initialStrategy.FuelPerLapLiters);
            Assert.Equal("user history", initialStrategy.FuelPerLapSource);
        }
        else
        {
            Assert.Null(initialStrategy.FuelPerLapLiters);
        }

        Publish(DrivingFrame(profile, 1 + profile.LapSeconds * 0.51, 6, 0.51, run.StartingTank - 0.51 * run.FirstLapBurn));
        Publish(DrivingFrame(profile, profile.LapSeconds, 6, 0.99, run.StartingTank - 0.99 * run.FirstLapBurn));
        var before = Publish(DrivingFrame(profile, 1 + profile.LapSeconds, 7, 0, run.StartingTank - run.FirstLapBurn));
        AssertFuel(before, run.TankAtLastGreen);
        AssertOnePriorGreenLap(before, run.FirstLapBurn, 7 + lapOffset);
        var liveStrategy = FuelStrategyCalculator.From(before, burnHistory);
        AssertNear(run.FirstLapBurn, liveStrategy.FuelPerLapLiters);
        AssertNear(run.EffectiveCapacity / run.FirstLapBurn, liveStrategy.FullTankStintLaps);

        Publish(DrivingFrame(profile, run.EntrySeconds - 1, 7, 0.77, run.TankAtLaneEntry + 0.01 * run.FirstLapBurn));
        var entry = Publish(PitFrame(run, run.EntrySeconds, 7, 0.78,
            run.TankAtLaneEntry, speed: 18, atStall: false, delivered: false));
        AssertFuel(entry, run.TankAtLastGreen - run.BurnToLaneEntry);
        AssertOnePriorGreenLap(entry, run.FirstLapBurn, 7 + lapOffset);
        AssertRelease(v1, settings, entry, "pit road");

        if (kind != StopKind.DriveThrough)
        {
            var atStall = Publish(PitFrame(run, run.ArrivalSeconds, 7, 0.93,
                run.TankAtStall, speed: 0, atStall: true, delivered: false));
            AssertFuel(atStall, run.TankAtLaneEntry - run.EntryTravelBurn);
            AssertOnePriorGreenLap(atStall, run.FirstLapBurn, 7 + lapOffset);
            AssertRequest(v1, settings, atStall, run.FuelSelected, run.SelectedLiters);
            Assert.Equal(run.ChangesTires ? 4 : 0, atStall.Models.PitService.Request.RequestedTireCount);

            for (var sampleIndex = 1; sampleIndex <= 7; sampleIndex++)
            {
                var elapsed = run.StopSeconds * sampleIndex / 8;
                var transfer = Math.Min(run.DeliveredLiters, Math.Max(0, elapsed - 0.5) * profile.FillLitersPerSecond);
                var during = Publish(PitFrame(run, run.ArrivalSeconds + elapsed, 7, 0.93,
                    run.TankAtStall + transfer - run.StationaryBurn * sampleIndex / 8,
                    speed: 0, atStall: true, delivered: false,
                    focusElsewhere: run.SwitchCamera && sampleIndex >= 4));
                AssertOnePriorGreenLap(during, run.FirstLapBurn, 7 + lapOffset);

                if (sampleIndex == 4)
                {
                    AssertFuelDisplay(v1, settings, during, run.TankAtStall + transfer - run.StationaryBurn / 2);
                    var v2During = AssertFuelDisplay(v2, settings, during, run.TankAtStall + transfer - run.StationaryBurn / 2);
                    AssertV2BurnComparison(v2During, profile, run.FirstLapBurn, exactHistory);
                    AssertRequest(v2, settings, during, run.FuelSelected, run.SelectedLiters);
                    AssertRelease(v2, settings, during, kind == StopKind.NoService ? "GREEN - go" : "RED - service active");
                    if (run.SwitchCamera)
                    {
                        Assert.Equal(OtherCar, during.Models.Reference.FocusCarIdx);
                        Assert.DoesNotContain(v2During.MetricSections!, section => section.Title == "Race Information");
                    }
                }
            }

            var endOfStop = Publish(PitFrame(run, run.ArrivalSeconds + run.StopSeconds, 7, 0.93,
                run.TankLeavingStall, speed: 0, atStall: true, delivered: true));
            AssertFuel(endOfStop, run.TankAtStall + run.DeliveredLiters - run.StationaryBurn);
            AssertFuelDisplay(v1, settings, endOfStop, run.TankLeavingStall);
            AssertFuelDisplay(v2, settings, endOfStop, run.TankLeavingStall);
            AssertRequest(v1, settings, endOfStop, !run.CompletedService && run.FuelSelected, run.SelectedLiters);
            Assert.Equal(run.SelectedLiters, endOfStop.Models.PitService.Request.FuelLiters);
        }

        // The counter wraps on pit road. Neither this lap nor the subsequent
        // partial out-lap is an eligible crossing-to-crossing green lap.
        var pitLine = Publish(PitFrame(run, run.ExitSeconds - 2, 8, 0,
            run.TankLeavingStall - 0.75 * run.ExitTravelBurn, speed: 18, atStall: false, delivered: true));
        AssertOnePriorGreenLap(pitLine, run.FirstLapBurn, 7 + lapOffset);
        var exit = Publish(AfterPitFrame(run, run.ExitSeconds, 8, 0.09, run.TankAtExit));
        AssertFuel(exit, run.TankAtLastGreen - run.BurnToLaneEntry - run.EntryTravelBurn
            - run.StationaryBurn + run.DeliveredLiters - run.ExitTravelBurn);
        AssertOnePriorGreenLap(exit, run.FirstLapBurn, 7 + lapOffset);
        AssertFuelDisplay(v1, settings, exit, run.TankAtExit);
        AssertV2BurnComparison(AssertFuelDisplay(v2, settings, exit, run.TankAtExit), profile, run.FirstLapBurn, exactHistory);
        CheckStationaryObservation(run, stationaryObservations);

        var firstPostPitCrossing = run.ExitSeconds + profile.LapSeconds * 0.91;
        var tankAfterOutLap = run.TankAtExit - 0.91 * run.NextLapBurn;
        Publish(AfterPitFrame(run, firstPostPitCrossing - 1, 8, 0.99, tankAfterOutLap + 0.01 * run.NextLapBurn));
        var outLap = Publish(AfterPitFrame(run, firstPostPitCrossing, 9, 0, tankAfterOutLap));
        AssertOnePriorGreenLap(outLap, run.FirstLapBurn, 7 + lapOffset);
        Publish(AfterPitFrame(run, firstPostPitCrossing + profile.LapSeconds * 0.99, 9, 0.99, tankAfterOutLap - 0.99 * run.NextLapBurn));
        var nextGreen = Publish(AfterPitFrame(run, firstPostPitCrossing + profile.LapSeconds, 10, 0,
            tankAfterOutLap - run.NextLapBurn));
        AssertFuel(nextGreen, tankAfterOutLap - run.NextLapBurn);
        Assert.Collection(nextGreen.FuelPerLapWindow.CleanSamples,
            prior => AssertGreenLap(prior, 7 + lapOffset, run.FirstLapBurn),
            next => AssertGreenLap(next, 10 + lapOffset, run.NextLapBurn));
        Assert.Equal(2, nextGreen.Fuel.MeasuredFuelPerLapSampleCount);
        AssertNear((run.FirstLapBurn + run.NextLapBurn) / 2,
            FuelStrategyCalculator.From(nextGreen, burnHistory).FuelPerLapLiters);
        var composition = FuelV2LiveSnapshotComposer.From(nextGreen);
        AssertNear(run.NextLapBurn, composition.BurnWindows.Last?.Value);
        AssertNear(run.EffectiveCapacity, composition.Capacity.EffectiveCapacityLiters);

        var beforeBudget = FuelV2LiveSnapshotComposer.From(before).LapBudget;
        if (checkpoint is not null)
        {
            Assert.Equal(checkpoint.TotalSeconds, nextGreen.Models.Session.SessionTimeTotalSeconds);
            AssertNear(checkpoint.TotalSeconds - (checkpoint.ElapsedSeconds + firstPostPitCrossing + profile.LapSeconds),
                nextGreen.Models.Session.SessionTimeRemainSeconds);
            Assert.Equal(LiveRaceLapBudgetSource.TimedLiveClock, beforeBudget.ProjectionSource);
            Assert.Equal(LiveRaceLapBudgetSource.TimedLiveClock, composition.LapBudget.ProjectionSource);
            Assert.True(beforeBudget.PrimaryLapsRemaining > 0);
            Assert.True(composition.LapBudget.PrimaryLapsRemaining > 0);
            Assert.True(composition.LapBudget.PrimaryLapsRemaining < beforeBudget.PrimaryLapsRemaining);
            AssertV2BurnComparison(AssertFuelDisplay(v2, settings, nextGreen, tankAfterOutLap - run.NextLapBurn),
                profile, run.NextLapBurn, exactHistory);
        }

        return new PitPhaseEvidence(beforeBudget.PrimaryLapsRemaining, composition.LapBudget.PrimaryLapsRemaining);
    }

    private static void CheckStationaryObservation(PitTimeline run, List<PitServiceStationaryServiceObservation> observations)
    {
        if (run.Kind == StopKind.DriveThrough)
        {
            Assert.Empty(observations);
            return;
        }

        var stop = Assert.Single(observations);
        AssertNear(run.StopSeconds, stop.DurationSeconds);
        AssertNear(run.TankAtStall, stop.EntryFuelLiters);
        AssertNear(run.TankLeavingStall, stop.ExitFuelLiters);
        AssertNear(run.DeliveredLiters - run.StationaryBurn, stop.NetFuelDeltaLiters);
        Assert.Equal(run.FuelSelected, stop.EntryRequest.Fuel);
        AssertNear(run.SelectedLiters, stop.EntryRequest.FuelLiters);
        Assert.Equal(run.ChangesTires ? 1 : 0, stop.TireSetsUsedDelta);
        Assert.Equal(run.Kind == StopKind.RepairsOnly, stop.SawRepair);
        Assert.Equal(run.Kind != StopKind.NoService, stop.SawServiceActive);
        if (run.DeliveredLiters > 0)
        {
            AssertNear(run.DeliveredLiters, stop.PositiveFuelAddedLiters);
            Assert.True(stop.FuelFlowDurationSeconds is > 0);
            Assert.DoesNotContain("no-observed-fuel-flow", stop.QualificationFlags);
        }
        else
        {
            Assert.Null(stop.PositiveFuelAddedLiters);
            Assert.Null(stop.FuelFlowDurationSeconds);
            Assert.Contains("no-observed-fuel-flow", stop.QualificationFlags);
            if (run.ChangesTires)
            {
                Assert.Equal(PitServiceRequestChangeClassifications.CompletionClear, stop.RequestChangeClassification);
                Assert.Equal(PitServiceTireExecutionState.Confirmed, PitServiceTireChangeClassifier.Classify(stop).ExecutionState);
            }
        }
    }

    private static void AssertFuel(LiveTelemetrySnapshot snapshot, double expected)
    {
        Assert.True(snapshot.Models.FuelPit.FuelLevelEvidence.IsUsable);
        AssertNear(expected, snapshot.Fuel.FuelLevelLiters);
        AssertNear(expected, FuelV2LiveSnapshotComposer.From(snapshot).FuelCheckpoints.Current?.Liters);
    }

    private static void AssertOnePriorGreenLap(LiveTelemetrySnapshot snapshot, double expected, int completedLap)
    {
        AssertGreenLap(Assert.Single(snapshot.FuelPerLapWindow.CleanSamples), completedLap, expected);
        Assert.Equal(1, snapshot.Fuel.MeasuredFuelPerLapSampleCount);
        AssertNear(expected, snapshot.Fuel.FuelPerLapLiters);
    }

    private static void AssertGreenLap(LiveFuelPerLapAcceptedSample sample, int lap, double expected)
    {
        Assert.Equal(lap, sample.CompletedLapNumber);
        AssertNear(expected, sample.FuelUsedLiters);
        AssertNear(1, sample.ProgressDeltaLaps);
        Assert.False(sample.HadOffTrackTime);
    }

    private static void AssertNear(double expected, double? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected, actual.Value, precision: 6);
    }

    private static BrowserOverlayDisplayModel AssertFuelDisplay(
        BrowserOverlayModelFactory factory, ApplicationSettings settings, LiveTelemetrySnapshot snapshot, double tank)
    {
        var fuel = BrowserModel(factory, settings, "fuel-calculator", snapshot);
        var current = Assert.Single(fuel.Metrics.SelectMany(row => row.Segments), segment => segment.Label == "Current");
        Assert.Equal(Liters(tank), current.Value);
        return fuel;
    }

    private static void AssertV2BurnComparison(
        BrowserOverlayDisplayModel fuel, CarTrackProfile profile, double measuredBurn, bool exactHistory)
    {
        var historyEvidence = fuel.FuelStrategyEvidence!.HistoricalFuel!;
        Assert.Equal(exactHistory ? "selected-exact-history" : "unavailable", historyEvidence.State);
        Assert.Equal(exactHistory ? "race" : null, historyEvidence.SelectedSessionFamily);
        Assert.False(historyEvidence.CanDriveAdvice);

        var usage = Assert.Single(fuel.Metrics, row => row.Label == "Fuel/Lap");
        Assert.Equal(Liters(measuredBurn) + "/lap", Assert.Single(usage.Segments, segment => segment.Label == "Last").Value);
        Assert.Equal(exactHistory ? Liters(HistoryBurn(profile)) + "/lap" : "--",
            Assert.Single(usage.Segments, segment => segment.Label == "History").Value);
    }

    private static void AssertRequest(
        BrowserOverlayModelFactory factory, ApplicationSettings settings, LiveTelemetrySnapshot snapshot, bool selected, double liters)
    {
        var pit = BrowserModel(factory, settings, "pit-service", snapshot);
        var row = Assert.Single(pit.Metrics, metric => metric.Label == "Fuel request");
        Assert.Equal(selected ? "Yes" : "No", Assert.Single(row.Segments, segment => segment.Label == "Requested").Value);
        Assert.Equal(selected ? Liters(liters) : "--", Assert.Single(row.Segments, segment => segment.Label == "Selected").Value);
    }

    private static void AssertRelease(
        BrowserOverlayModelFactory factory, ApplicationSettings settings, LiveTelemetrySnapshot snapshot, string expected)
    {
        var pit = BrowserModel(factory, settings, "pit-service", snapshot);
        Assert.Equal(expected, Assert.Single(pit.Metrics, row => row.Label == "Release").Value);
    }

    private static BrowserOverlayDisplayModel BrowserModel(
        BrowserOverlayModelFactory factory, ApplicationSettings settings, string overlay, LiveTelemetrySnapshot snapshot)
    {
        Assert.True(factory.TryBuild(overlay, snapshot, settings, snapshot.LastUpdatedAtUtc!.Value, out var response));
        Assert.True(response.Model.ShouldRender, $"{overlay}: {response.Model.Status}");
        return response.Model;
    }

    private static string Liters(double amount) => amount.ToString("0.0", CultureInfo.InvariantCulture) + " L";

    private static HistoricalTelemetrySample AtEnduranceCheckpoint(
        HistoricalTelemetrySample sample, FuelEnduranceCheckpoint checkpoint, int lapOffset)
    {
        // Sample clock, leader progress, and lap counters reflect the remote
        // race phase, but only the few local pit/green laps are replayed.
        var sessionTime = checkpoint.ElapsedSeconds + sample.SessionTime;
        var leaderProgress = checkpoint.CompletedLaps + 1.35 + sample.SessionTime / checkpoint.PaceSeconds;
        var leaderLap = (int)Math.Floor(leaderProgress);
        return sample with
        {
            CapturedAtUtc = Start.AddSeconds(sessionTime),
            SessionTime = sessionTime,
            SessionTick = (int)Math.Round(sessionTime * 60),
            SessionTimeRemain = checkpoint.TotalSeconds - sessionTime,
            SessionTimeTotal = checkpoint.TotalSeconds,
            SessionLapsRemainEx = 32767,
            SessionLapsTotal = 32767,
            Lap = sample.Lap + lapOffset,
            LapCompleted = sample.LapCompleted + lapOffset,
            FocusLapCompleted = sample.FocusCarIdx == OtherCar ? leaderLap : sample.FocusLapCompleted + lapOffset,
            FocusLapDistPct = sample.FocusCarIdx == OtherCar ? leaderProgress - leaderLap : sample.FocusLapDistPct,
            TeamLapCompleted = sample.TeamLapCompleted + lapOffset,
            TeamPosition = 2,
            TeamClassPosition = 2,
            LeaderCarIdx = OtherCar,
            LeaderLapCompleted = leaderLap,
            LeaderLapDistPct = leaderProgress - leaderLap,
            LeaderLastLapTimeSeconds = checkpoint.PaceSeconds,
            ClassLeaderCarIdx = OtherCar,
            ClassLeaderLapCompleted = leaderLap,
            ClassLeaderLapDistPct = leaderProgress - leaderLap,
            ClassLeaderLastLapTimeSeconds = checkpoint.PaceSeconds
        };
    }

    private static HistoricalTelemetrySample DrivingFrame(CarTrackProfile profile, double seconds, int completed, double progress, double tank) =>
        new(
            CapturedAtUtc: Start.AddSeconds(seconds),
            SessionTime: seconds,
            SessionTick: (int)Math.Round(seconds * 60),
            SessionInfoUpdate: 1,
            IsOnTrack: true,
            IsInGarage: false,
            OnPitRoad: false,
            PitstopActive: false,
            PlayerCarInPitStall: false,
            FuelLevelLiters: tank,
            FuelLevelPercent: tank / profile.PhysicalTankLiters,
            FuelUsePerHourKg: 0.75 * profile.GreenBurnLiters * 3600 / profile.LapSeconds,
            SpeedMetersPerSecond: profile.TrackLengthKm * 1000 / profile.LapSeconds,
            Lap: completed + 1,
            LapCompleted: completed,
            LapDistPct: progress,
            LapLastLapTimeSeconds: profile.LapSeconds,
            LapBestLapTimeSeconds: profile.LapSeconds,
            AirTempC: 20,
            TrackTempCrewC: 26,
            TrackWetness: 1,
            WeatherDeclaredWet: false,
            PlayerTireCompound: 0,
            SessionLapsRemainEx: 80 - completed,
            SessionLapsTotal: 80,
            SessionState: 4,
            SessionFlags: 0x4,
            PlayerCarIdx: Player,
            RawCamCarIdx: Player,
            FocusCarIdx: Player,
            FocusLapCompleted: completed,
            FocusLapDistPct: progress,
            TeamLapCompleted: completed,
            TeamLapDistPct: progress,
            PlayerTrackSurface: 3,
            PitServiceStatus: 0,
            PitServiceFlags: 0,
            TireSetsUsed: 1,
            IsOnTrackCar: true);

    private static HistoricalTelemetrySample PitFrame(
        PitTimeline run, double seconds, int completed, double progress, double tank,
        double speed, bool atStall, bool delivered, bool focusElsewhere = false)
    {
        var serviceActive = atStall && run.Kind != StopKind.NoService && !delivered;
        var flagsCleared = delivered && run.CompletedService;
        var tiresApplied = delivered && run.ChangesTires;
        return DrivingFrame(run.Profile, seconds, completed, progress, tank) with
        {
            IsOnTrack = !focusElsewhere,
            OnPitRoad = true,
            TeamOnPitRoad = true,
            PitstopActive = serviceActive,
            PlayerCarInPitStall = atStall,
            FuelUsePerHourKg = atStall ? 0 : 3.6,
            SpeedMetersPerSecond = speed,
            RawCamCarIdx = focusElsewhere ? OtherCar : Player,
            FocusCarIdx = focusElsewhere ? OtherCar : Player,
            FocusLapDistPct = focusElsewhere ? 0.25 : progress,
            PlayerTrackSurface = atStall ? 1 : 2,
            PitServiceStatus = serviceActive ? 1 : atStall && flagsCleared ? 2 : 0,
            PitServiceFlags = flagsCleared ? 0 : run.SelectionFlags,
            PitServiceFuelLiters = run.SelectedLiters,
            PitRepairLeftSeconds = run.Kind == StopKind.RepairsOnly && serviceActive
                ? run.ArrivalSeconds + run.StopSeconds - seconds
                : 0,
            TireSetsUsed = tiresApplied ? 2 : 1,
            LeftFrontTiresUsed = tiresApplied ? 2 : 1,
            RightFrontTiresUsed = tiresApplied ? 2 : 1,
            LeftRearTiresUsed = tiresApplied ? 2 : 1,
            RightRearTiresUsed = tiresApplied ? 2 : 1,
        };
    }

    private static HistoricalTelemetrySample AfterPitFrame(
        PitTimeline run, double seconds, int completed, double progress, double tank)
    {
        var tiresUsed = run.ChangesTires ? 2 : 1;
        return DrivingFrame(run.Profile, seconds, completed, progress, tank) with
        {
            PitServiceFlags = run.CompletedService ? 0 : run.SelectionFlags,
            PitServiceFuelLiters = run.SelectedLiters,
            TireSetsUsed = tiresUsed,
            LeftFrontTiresUsed = tiresUsed,
            RightFrontTiresUsed = tiresUsed,
            LeftRearTiresUsed = tiresUsed,
            RightRearTiresUsed = tiresUsed
        };
    }

    private static string SessionYaml(CarTrackProfile car, double capacityFactor, FuelEnduranceCheckpoint? checkpoint = null) => FormattableString.Invariant($$"""
WeekendInfo:
 EventType: Race
 TrackID: {{car.TrackId}}
 TrackName: {{car.Track}}
 TrackConfigName: {{car.Track}}
 TrackLength: {{car.TrackLengthKm}} km
 TrackPitSpeedLimit: 72 kph
SessionInfo:
 CurrentSessionNum: 0
 Sessions:
 - SessionNum: 0
   SessionType: Race
   SessionName: RACE
   SessionTime: {{(checkpoint is null ? "unlimited" : FormattableString.Invariant($"{checkpoint.TotalSeconds} sec"))}}
   SessionLaps: {{(checkpoint is null ? "80" : "unlimited")}}
DriverInfo:
 DriverCarIdx: {{Player}}
 DriverCarFuelMaxLtr: {{car.PhysicalTankLiters}}
 DriverCarFuelKgPerLtr: 0.75
 DriverCarMaxFuelPct: {{capacityFactor}}
 DriverCarEstLapTime: {{car.LapSeconds}}
 Drivers:
 - CarIdx: {{Player}}
   CarPath: {{car.Car}}
   CarScreenName: {{car.Car}}
   CarClassID: 1
   CarNumber: "36"
   IsSpectator: 0
 - CarIdx: {{OtherCar}}
   CarPath: {{car.Car}}
   CarClassID: 1
   CarNumber: "1"
   IsSpectator: 0
""");

    private sealed record CarTrackProfile(
        string Car, string Track, int TrackId, double PhysicalTankLiters, double TrackLengthKm, double LapSeconds,
        double GreenBurnLiters, double FillLitersPerSecond, double LaneTransitSeconds);

    private sealed record PitPhaseEvidence(int? BeforeLaps, int? AfterLaps);

    private sealed class PitTimeline(CarTrackProfile profile, StopKind kind, int durationBand, int variant)
    {
        public CarTrackProfile Profile { get; } = profile;
        public StopKind Kind { get; } = kind;
        public double CapacityFactor => variant switch { 1 => 0.8, 3 => 0.65, _ => 1 };
        public double EffectiveCapacity => Profile.PhysicalTankLiters * CapacityFactor;
        public double StartingTank => EffectiveCapacity * (0.29 + 0.16 * variant);
        public double FirstLapBurn => Profile.GreenBurnLiters * (0.94 + 0.04 * variant);
        public double NextLapBurn => FirstLapBurn * 1.11;
        public double BurnToLaneEntry => FirstLapBurn * 0.78;
        public double EntryTravelBurn => Profile.GreenBurnLiters * (0.06 + 0.01 * durationBand);
        public double ExitTravelBurn => Profile.GreenBurnLiters * (0.07 + 0.015 * durationBand);
        public double StationaryBurn => Kind is StopKind.NoService or StopKind.RepairsOnly ? 0.018 * (durationBand + 1) : 0;
        public double TankAtLastGreen => StartingTank - FirstLapBurn;
        public double TankAtLaneEntry => TankAtLastGreen - BurnToLaneEntry;
        public double TankAtStall => TankAtLaneEntry - EntryTravelBurn;
        public double TankLeavingStall => TankAtStall + DeliveredLiters - StationaryBurn;
        public double TankAtExit => TankLeavingStall - ExitTravelBurn;
        public double EntrySeconds => 1 + Profile.LapSeconds * 1.78;
        public double ArrivalSeconds => EntrySeconds + 0.52 * LaneTravelSeconds;
        public double ExitSeconds => EntrySeconds + LaneTravelSeconds + StopSeconds;
        public double LaneTravelSeconds => Profile.LaneTransitSeconds + 2 * durationBand;
        public double StopSeconds => Kind switch
        {
            StopKind.DriveThrough => 0,
            StopKind.NoService => 2.4 + 1.6 * durationBand,
            StopKind.RepairsOnly => 18 + 18 * durationBand,
            StopKind.TiresOnly or StopKind.TiresOnlyWithFuelSelected => 14 + 8 * durationBand,
            StopKind.PartialFill => 5 + 5 * durationBand,
            _ => 22 + 14 * durationBand
        };
        public bool FuelSelected => Kind is StopKind.TiresOnlyWithFuelSelected or StopKind.FuelOnly
            or StopKind.FuelAndTires or StopKind.PartialFill;
        public bool ChangesTires => Kind is StopKind.TiresOnly or StopKind.TiresOnlyWithFuelSelected or StopKind.FuelAndTires;
        public bool CompletedService => Kind is StopKind.FuelOnly or StopKind.FuelAndTires or StopKind.TiresOnly
            or StopKind.TiresOnlyWithFuelSelected or StopKind.RepairsOnly;
        public bool SwitchCamera => Profile.Car == "bmw-m2" && variant % 2 == 1
            && Kind is StopKind.FuelOnly or StopKind.FuelAndTires or StopKind.PartialFill;
        public int SelectionFlags => (FuelSelected ? FuelFlag : 0) | (ChangesTires ? AllFourTires : 0);
        public double SelectedLiters => variant == 3 ? Profile.PhysicalTankLiters : 10 + 4 * durationBand + 2 * variant;
        public double DeliveredLiters => Kind switch
        {
            StopKind.FuelOnly or StopKind.FuelAndTires => Math.Min(SelectedLiters, EffectiveCapacity - TankAtStall),
            StopKind.PartialFill => Math.Min(
                Math.Min(SelectedLiters * 0.39, (EffectiveCapacity - TankAtStall) * 0.65),
                Profile.FillLitersPerSecond * (StopSeconds - 1)),
            _ => 0
        };
    }

    private enum StopKind
    {
        DriveThrough,
        NoService,
        RepairsOnly,
        TiresOnly,
        TiresOnlyWithFuelSelected,
        FuelOnly,
        FuelAndTires,
        PartialFill,
    }
}
