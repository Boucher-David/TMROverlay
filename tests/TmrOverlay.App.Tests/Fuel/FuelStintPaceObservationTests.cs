using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;
using Xunit.Abstractions;

namespace TmrOverlay.App.Tests.Fuel;

public sealed class FuelStintPaceObservationTests(ITestOutputHelper output)
{
    private const int Local = 10;
    private const int LappedCar = 11;
    private const double StartingTank = 60d;
    private const double NormalBurn = 3d;
    private static readonly DateTimeOffset Start = new(2026, 12, 13, 19, 50, 0, TimeSpan.Zero);

    [Fact]
    public void LighterTankWithinOneStint_ChangesRollingPaceWithoutChangingBurn()
    {
        // The fixture supplies a weight effect while keeping burn, tire compound,
        // and race conditions fixed. The app receives the lap time, not the cause.
        var laps = FuelWeightedLaps(10);
        var snapshots = Replay(laps);
        var older = snapshots[7];
        var lighter = snapshots[9];

        Assert.Equal(102.4d, laps[0].Seconds, precision: 8);
        Assert.Equal(100.24d, laps[9].Seconds, precision: 8);
        Assert.Equal(101.56d, Assert.IsType<double>(older.Models.RaceProjection.TeamPaceSeconds), precision: 8);
        Assert.Equal(101.08d, Assert.IsType<double>(lighter.Models.RaceProjection.TeamPaceSeconds), precision: 8);
        Assert.Equal(lighter.Models.RaceProjection.TeamPaceSeconds, lighter.Models.RaceProgress.RacePaceSeconds);
        Assert.Equal("rolling team pace (8 clean laps)", lighter.Models.RaceProjection.TeamPaceSource);
        Assert.All(lighter.FuelPerLapWindow.CleanSamples, lap => AssertBurn(NormalBurn, lap.FuelPerLapLiters));
        AssertBurn(NormalBurn, FuelV2LiveSnapshotComposer.From(lighter).BurnWindows.Last?.Value);
        output.WriteLine("Lighter fuel fixture: 102.40 → 100.24 s lap times; rolling model 101.56 → 101.08 s across laps 8–10; burn remains 3.00 L/lap. The model attributes no portion of the change to weight.");
    }

    [Fact]
    public void DeliberateSaving_CompareTheSameFuelLoadBeforeOneDifferentLap()
    {
        var laps = FuelWeightedLaps(7);
        var baseline = Replay(laps)[^1];
        var saving = Replay([.. laps[..^1], new PaceLap(laps[^1].Seconds + 1.6d, 2.55d)])[^1];
        var ordinaryLap = baseline.FuelPerLapWindow.CleanSamples.Last();
        var savingLap = saving.FuelPerLapWindow.CleanSamples.Last();

        AssertBurn(42d, ordinaryLap.FuelStartLiters);
        Assert.Equal(ordinaryLap.FuelStartLiters, savingLap.FuelStartLiters);
        Assert.Equal(1.6d, savingLap.ElapsedSeconds - ordinaryLap.ElapsedSeconds, precision: 8);
        Assert.Equal(0.45d, ordinaryLap.FuelUsedLiters - savingLap.FuelUsedLiters, precision: 8);
        AssertBurn(2.55d, FuelV2LiveSnapshotComposer.From(saving).BurnWindows.Last?.Value);
        Assert.Equal(101.68d, Assert.IsType<double>(baseline.Models.RaceProjection.TeamPaceSeconds), precision: 8);
        Assert.Equal(101.92d, Assert.IsType<double>(saving.Models.RaceProjection.TeamPaceSeconds), precision: 8);
        output.WriteLine("Same 42.0 L at lap start: saving costs 1.60 s for 0.45 L. The rolling pace moves only 0.24 s (101.68 → 101.92), and no distinct saving-pace model is inferred.");
    }

    [Theory]
    [InlineData(1, 4d, 7, 100d, 7, 2.6d)]
    [InlineData(2, 4d, 8, 100.666666667d, 8, 2.6d)]
    [InlineData(1, 25d, 6, 100d, 6, NormalBurn)]
    [InlineData(2, 25d, 6, 100d, 6, NormalBurn)]
    public void TrafficEvidence_OnlySevereSlowLapsStayOutOfRepresentativeBurn(
        int affectedLaps, double delay, int expectedPaceSamples, double expectedPace,
        int expectedBurnSamples, double expectedBurn)
    {
        var normal = Enumerable.Repeat(new PaceLap(100d, NormalBurn), 6);
        var traffic = Enumerable.Repeat(new PaceLap(100d + delay, 2.6d, InTraffic: true), affectedLaps);
        var last = Replay([.. normal, .. traffic])[^1];
        var projection = last.Models.RaceProjection;
        var raw = Assert.IsType<HistoricalTelemetrySample>(last.LatestSample);
        Assert.Single(raw.NearbyCars!);
        Assert.Equal($"rolling team pace ({expectedPaceSamples} clean laps)", projection.TeamPaceSource);
        Assert.Equal(expectedPace, Assert.IsType<double>(projection.TeamPaceSeconds), precision: 8);
        Assert.Equal(expectedBurnSamples, last.FuelPerLapWindow.AcceptedSampleCount);
        AssertBurn(expectedBurn, last.Fuel.MeasuredFuelPerLapMinimumLiters);
        var burn = FuelV2LiveSnapshotComposer.From(last).BurnWindows;
        AssertBurn(expectedBurn, burn.Last?.Value);
        AssertBurn(expectedBurn, burn.Min?.Value);
        AssertBurn(StartingTank - 6 * NormalBurn - affectedLaps * 2.6d, raw.FuelLevelLiters);
        AssertBurn(raw.FuelLevelLiters, last.Fuel.FuelLevelLiters);
        AssertBurn(100d + delay, raw.LapLastLapTimeSeconds);
        output.WriteLine(
            $"Traffic fixture: {affectedLaps} laps at +{delay:0}s; rolling pace {projection.TeamPaceSeconds:0.00}s "
            + $"from {expectedPaceSamples} accepted laps. Burn uses {expectedBurnSamples} laps at a {expectedBurn:0.00} L/lap minimum, "
            + $"with {last.Fuel.FuelLevelLiters:0.00} L still measured in the tank.");
    }

    [Theory]
    [InlineData(81d, false, true)]
    [InlineData(104d, true, true)]
    [InlineData(118d, false, true)]
    [InlineData(118.1d, false, false)]
    public void RepresentativeBurnPreservesFasterAndOrdinaryOffTrackLaps(
        double seconds, bool offTrack, bool expectedAccepted)
    {
        var ordinary = Enumerable.Repeat(new PaceLap(100d, NormalBurn), 3);
        var snapshots = Replay([.. ordinary, new PaceLap(seconds, 2.6d, OffTrack: offTrack)]);
        var last = snapshots[^1];

        Assert.Equal(expectedAccepted ? 4 : 3, last.FuelPerLapWindow.AcceptedSampleCount);
        var sample = last.FuelPerLapWindow.CleanSamples[^1];
        AssertBurn(expectedAccepted ? 2.6d : NormalBurn, sample.FuelPerLapLiters);
        Assert.Equal(expectedAccepted && offTrack, sample.HadOffTrackTime);
        AssertBurn(StartingTank - 3 * NormalBurn - 2.6d, last.Fuel.FuelLevelLiters);
    }

    [Fact]
    public void SevereSlowLapWithoutEnoughPreviousPaceRemainsMeasured()
    {
        var cold = Replay([new PaceLap(100d, NormalBurn), new PaceLap(100d, NormalBurn), new PaceLap(125d, 2.6d)])[^1];

        Assert.Equal(3, cold.FuelPerLapWindow.AcceptedSampleCount);
        AssertBurn(2.6d, FuelV2LiveSnapshotComposer.From(cold).BurnWindows.Min?.Value);
    }

    [Fact]
    public void RecentPaceAtLapStartCanIdentifyAnOutlierOnALongLayout()
    {
        var ordinary = Enumerable.Repeat(new PaceLap(480d, 8d), 3);
        var last = Replay([.. ordinary, new PaceLap(600d, 7d)], bestLapSeconds: 480d)[^1];

        Assert.Equal(3, last.FuelPerLapWindow.AcceptedSampleCount);
        AssertBurn(8d, FuelV2LiveSnapshotComposer.From(last).BurnWindows.Min?.Value);
        AssertBurn(29d, last.Fuel.FuelLevelLiters);
    }

    [Fact]
    public void RepeatedSlowerGreenLapsEventuallyEstablishTheNewPace()
    {
        var ordinary = Enumerable.Repeat(new PaceLap(100d, NormalBurn), 5);
        var sustained = Enumerable.Repeat(new PaceLap(125d, 2.6d), 4);
        var snapshots = Replay([.. ordinary, .. sustained]);

        Assert.Equal(new[] { 5, 5, 5, 6 }, snapshots.Skip(5).Select(snapshot => snapshot.FuelPerLapWindow.AcceptedSampleCount));
        AssertBurn(2.6d, FuelV2LiveSnapshotComposer.From(snapshots[^1]).BurnWindows.Min?.Value);
    }

    private static void AssertBurn(double expected, double? actual)
    {
        Assert.Equal(expected, Assert.IsType<double>(actual), precision: 8);
    }

    private static PaceLap[] FuelWeightedLaps(int numberOfLaps)
    {
        return Enumerable.Range(0, numberOfLaps)
            .Select(index => new PaceLap(100d + 0.08d * (StartingTank - index * NormalBurn - 30d), NormalBurn))
            .ToArray();
    }

    private static IReadOnlyList<LiveTelemetrySnapshot> Replay(IReadOnlyList<PaceLap> laps, double bestLapSeconds = 100d)
    {
        var store = new LiveTelemetryStore();
        store.MarkCollectionStarted("synthetic-stint-pace", Start);
        store.ApplySessionInfo("""
            WeekendInfo:
             EventType: Race
             TrackID: 42
             TrackName: synthetic-stint-pace
             TrackConfigName: full
             TrackLength: 4.2 km
            SessionInfo:
             CurrentSessionNum: 0
             Sessions:
             - SessionNum: 0
               SessionType: Race
               SessionTime: 14400 sec
               SessionLaps: unlimited
            DriverInfo:
             DriverCarIdx: 10
             DriverCarFuelMaxLtr: 65
             DriverCarFuelKgPerLtr: 0.75
             DriverCarMaxFuelPct: 1
             Drivers:
             - CarIdx: 10
               CarPath: synthetic-stint-pace
               CarClassID: 1
               IsSpectator: 0
             - CarIdx: 11
               CarPath: synthetic-stint-pace
               CarClassID: 1
               IsSpectator: 0
            """);
        var tank = StartingTank;
        var seconds = 1d;
        var completed = 12;
        double? lastLapSeconds = null;
        var snapshots = new List<LiveTelemetrySnapshot>(laps.Count);
        store.RecordFrame(Frame(seconds - 1d, completed - 1, 0.99d, tank, lastLapSeconds, bestLapSeconds));
        store.RecordFrame(Frame(seconds, completed, 0d, tank, lastLapSeconds, bestLapSeconds));
        foreach (var lap in laps)
        {
            store.RecordFrame(Frame(seconds + lap.Seconds * 0.99d, completed, 0.99d,
                tank - lap.Burn * 0.99d, lastLapSeconds, bestLapSeconds, lap.InTraffic, lap.OffTrack));
            seconds += lap.Seconds;
            tank -= lap.Burn;
            lastLapSeconds = lap.Seconds;
            bestLapSeconds = Math.Min(bestLapSeconds, lap.Seconds);
            store.RecordFrame(Frame(seconds, ++completed, 0d, tank, lastLapSeconds, bestLapSeconds, lap.InTraffic));
            snapshots.Add(store.Snapshot());
        }

        return snapshots;
    }

    private static HistoricalTelemetrySample Frame(
        double seconds, int completed, double progress, double tank, double? lastLapSeconds,
        double bestLapSeconds, bool inTraffic = false, bool offTrack = false)
    {
        return new HistoricalTelemetrySample(
            CapturedAtUtc: Start.AddSeconds(seconds),
            SessionTime: seconds + 1200d,
            SessionTick: (int)Math.Round((seconds + 1200d) * 60d),
            SessionInfoUpdate: 1,
            IsOnTrack: true,
            IsInGarage: false,
            OnPitRoad: false,
            PitstopActive: false,
            PlayerCarInPitStall: false,
            FuelLevelLiters: tank,
            FuelLevelPercent: tank / 65d,
            FuelUsePerHourKg: 81d,
            SpeedMetersPerSecond: 42d,
            Lap: completed + 1,
            LapCompleted: completed,
            LapDistPct: progress,
            LapLastLapTimeSeconds: lastLapSeconds,
            LapBestLapTimeSeconds: bestLapSeconds,
            AirTempC: 20d,
            TrackTempCrewC: 25d,
            TrackWetness: 0,
            WeatherDeclaredWet: false,
            PlayerTireCompound: 0,
            SessionTimeRemain: 13200d - seconds,
            SessionTimeTotal: 14400d,
            SessionLapsRemainEx: 32767,
            SessionLapsTotal: 32767,
            SessionState: 4,
            SessionFlags: 0x4,
            PlayerCarIdx: Local,
            RawCamCarIdx: Local,
            FocusCarIdx: Local,
            FocusLapCompleted: completed,
            FocusLapDistPct: progress,
            TeamLapCompleted: completed,
            TeamLapDistPct: progress,
            TeamLastLapTimeSeconds: lastLapSeconds,
            TeamBestLapTimeSeconds: bestLapSeconds,
            TeamPosition: 1,
            TeamClassPosition: 1,
            LeaderCarIdx: Local,
            LeaderLapCompleted: completed,
            LeaderLapDistPct: progress,
            LeaderLastLapTimeSeconds: lastLapSeconds,
            LeaderBestLapTimeSeconds: bestLapSeconds,
            PlayerTrackSurface: offTrack ? 0 : 3,
            NearbyCars: inTraffic
                ? [new HistoricalCarProximity(LappedCar, completed - 1, progress + 0.005d,
                    F2TimeSeconds: null, EstimatedTimeSeconds: null, Position: 2, ClassPosition: 2,
                    CarClass: 1, TrackSurface: 3, OnPitRoad: false)]
                : [],
            IsOnTrackCar: true);
    }

    private sealed record PaceLap(double Seconds, double Burn, bool InTraffic = false, bool OffTrack = false);
}
