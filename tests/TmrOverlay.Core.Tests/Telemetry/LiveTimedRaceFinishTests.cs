using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.Core.Tests.Telemetry;

public sealed class LiveTimedRaceFinishTests
{
    private static readonly DateTimeOffset Start = new(2026, 5, 22, 20, 48, 47, TimeSpan.Zero);
    private const int Player = 19;
    private const int Leader = 1;
    private const int WhiteFlags = 0x10040002;
    private const int CheckeredFlags = 0x10040001;
    private const string SessionYaml = """
WeekendInfo:
 EventType: Race
SessionInfo:
 CurrentSessionNum: 1
 Sessions:
 - SessionNum: 1
   SessionType: Race
   SessionName: RACE
   SessionTime: 2700 sec
   SessionLaps: unlimited
DriverInfo:
 DriverCarIdx: 19
 DriverCarFuelMaxLtr: 75
 DriverCarMaxFuelPct: 0.8
 Drivers:
 - CarIdx: 19
   IsSpectator: 0
""";

    [Fact]
    public void DallaraTimedFinish_TracksClockLeaderAndLocalCrossingsAcrossSessionInfoRefresh()
    {
        var store = NewStore();
        // Raw Dallara P217 capture 20260522-204847-774, rounded to the
        // precision needed here. The global flag lagged the winner's crossing.
        store.RecordFrame(Frame(2903.183333, 4, 0.016667, 5, 0.538944, 5, 0.981188));
        store.RecordFrame(Frame(2903.200000, 4, 0d, 5, 0.538979, 5, 0.981208));
        AssertPending(store, expected: 0.461021d);

        store.RecordFrame(Frame(2906.516667, 5, -1d, 5, 0.546616, 5, 0.986375));
        Assert.Equal(LiveTimedRaceFinish.Unobserved, store.Snapshot().Models.Session.TimedFinish);
        AssertPending(store, expected: 0.453384d);
        store.RecordFrame(Frame(2912.183333, 5, -1d, 5, 0.561d, 5, 0.99997));
        store.RecordFrame(Frame(2912.200000, 5, -1d, 5, 0.561d, 6, 0.00002));
        Assert.Equal(LiveTimedRaceFinish.LeaderCrossingObserved, store.Snapshot().Models.Session.TimedFinish);

        store.ApplySessionInfo(SessionYaml);
        store.RecordFrame(Frame(3103.650000, 5, 475.494933d, 5, 0.999972, -1, -1d) with { SessionFlags = CheckeredFlags });
        AssertPending(store, expected: 0.000028d);
        store.RecordFrame(Frame(3103.666667, 5, 475.478267d, 6, 0.000015, -1, -1d) with { SessionFlags = CheckeredFlags });

        var finished = store.Snapshot();
        Assert.Equal(LiveTimedRaceFinish.LocalCrossingObserved, finished.Models.Session.TimedFinish);
        Assert.Equal(0d, finished.Models.RaceProgress.RaceLapsRemaining);
        Assert.Equal("session ended", finished.Models.RaceProgress.RaceLapsRemainingSource);
        var fuel = FuelStrategyCalculator.From(finished, SessionHistoryLookupResult.Empty(finished.Combo));
        Assert.Equal(0d, fuel.RaceLapsRemaining);
        Assert.Equal(0, FuelV2LiveSnapshotComposer.From(finished).LapBudget.PrimaryLapsRemaining);

        store.MarkDisconnected();
        store.MarkCollectionStarted("next-timed-race", Start.AddDays(1));
        store.ApplySessionInfo(SessionYaml);
        store.RecordFrame(Frame(300d, 4, 2400d, 0, 0.2d, 0, 0.4d));
        Assert.Equal(LiveTimedRaceFinish.Unobserved, store.Snapshot().Models.Session.TimedFinish);
        Assert.True(store.Snapshot().Models.RaceProgress.RaceLapsRemaining > 0d);
    }

    [Fact]
    public void TimedCheckered_GlobalFlagLeavesLocalPendingUntilPerCarProof()
    {
        var store = NewStore();
        var flag = Frame(103d, 5, -1d, 5, 0.30d, 6, 0.20d) with { SessionFlags = CheckeredFlags };
        store.RecordFrame(flag);
        AssertPending(store, expected: 0.70d);

        var recipient = new HistoricalCarProximity(
            Player, 6, 0d, null, null, null, null, null, 3, false, SessionFlags: 0x1);
        store.RecordFrame(Frame(106d, 5, -1d, 6, 0d, 6, 0.25d) with { AllCars = [recipient] });
        Assert.Equal(LiveTimedRaceFinish.LocalCheckeredFlag, store.Snapshot().Models.Session.TimedFinish);
        Assert.Equal(0d, store.Snapshot().Models.RaceProgress.RaceLapsRemaining);
    }

    [Fact]
    public void TimedRace_DebrisAdvisoryDoesNotLatchFullCoursePaceQuarantine()
    {
        var store = NewStore();
        store.RecordFrame(Frame(900d, 4, 1800d, 1, 0.90d, 2, 0.90d) with { SessionFlags = 0x00000040 });
        store.RecordFrame(Frame(905d, 4, 1795d, 2, 0.01d, 3, 0.01d) with { SessionFlags = 0x00000004 });

        var snapshot = store.Snapshot();
        Assert.False(snapshot.Models.RaceProjection.PaceTransitionActive);
        Assert.Empty(snapshot.FuelPerLapWindow.CleanSamples);
        Assert.True(snapshot.Models.RaceProgress.RaceLapsRemaining > 0d);
        Assert.True(FuelV2LiveSnapshotComposer.From(snapshot).LapBudget.PrimaryLapsRemaining > 0d);
    }

    private static void AssertPending(LiveTelemetryStore store, double expected)
    {
        var snapshot = store.Snapshot();
        Assert.Equal(expected, Assert.IsType<double>(snapshot.Models.RaceProgress.RaceLapsRemaining), precision: 6);
        Assert.Equal(LiveRaceProgressProjector.FinalCrossingPendingSource, snapshot.Models.RaceProgress.RaceLapsRemainingSource);
        var v1 = FuelStrategyCalculator.From(snapshot, SessionHistoryLookupResult.Empty(snapshot.Combo));
        Assert.Equal(expected, Assert.IsType<double>(v1.RaceLapsRemaining), precision: 6);
        Assert.False(FuelStrategyCalculator.HasMeasuredRaceFuelNeed(v1));
        var v2 = FuelV2LiveSnapshotComposer.From(snapshot).LapBudget;
        Assert.Equal(1, v2.PrimaryLapsRemaining);
        Assert.Contains(LiveRaceLapBudgetStateFlag.OwnCheckeredPending, v2.StateFlags);
        Assert.False(v2.CanDriveFuelAdvice);
    }

    private static LiveTelemetryStore NewStore()
    {
        var store = new LiveTelemetryStore();
        store.MarkCollectionStarted("dallara-timed-finish", Start);
        store.ApplySessionInfo(SessionYaml);
        return store;
    }

    private static HistoricalTelemetrySample Frame(
        double time, int state, double timer, int localLap, double localPhase, int leaderLap, double leaderPhase) =>
        new(Start.AddSeconds(time), time, (int)(time * 60d), 1,
            IsOnTrack: true, IsInGarage: false, OnPitRoad: false, PitstopActive: false, PlayerCarInPitStall: false,
            FuelLevelLiters: 12.34d, FuelLevelPercent: 0.16d, FuelUsePerHourKg: 100d, SpeedMetersPerSecond: 35d,
            Lap: localLap + 1, LapCompleted: localLap, LapDistPct: localPhase, LapLastLapTimeSeconds: 472.66d,
            LapBestLapTimeSeconds: 432d, AirTempC: 20d, TrackTempCrewC: 24d, TrackWetness: 1,
            WeatherDeclaredWet: false, PlayerTireCompound: 0,
            SessionTimeRemain: timer, SessionTimeTotal: 2700d, SessionLapsRemainEx: 32767, SessionLapsTotal: 32767,
            SessionState: state, SessionFlags: WhiteFlags,
            PlayerCarIdx: Player, RawCamCarIdx: Player, FocusCarIdx: Player,
            TeamLapCompleted: localLap, TeamLapDistPct: localPhase, TeamLastLapTimeSeconds: 472.66d,
            LeaderCarIdx: Leader, LeaderLapCompleted: leaderLap, LeaderLapDistPct: leaderPhase,
            LeaderLastLapTimeSeconds: 446.85d, PlayerTrackSurface: 3, IsOnTrackCar: true);
}
