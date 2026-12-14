using TmrOverlay.Core.History;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.Core.Tests.Telemetry;

public sealed class CompetitorStintGapReplayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GapAfterAnObservedStallKeepsOneEntryAndRequiresANewCompleteVisit(bool returnInPitLane)
    {
        var tracker = new CompetitorStintTracker();
        Step(tracker, 100, .80);
        Step(tracker, 101, .82, pit: true, surface: 2);
        Step(tracker, 102, .84, pit: true, surface: 1);
        Step(tracker, 103, .84, pit: true, surface: 1);

        Step(tracker, 120, .88, pit: returnInPitLane, surface: returnInPitLane ? 2 : 3);
        var exit = Step(tracker, 121, .90);
        var repeated = Step(tracker, 121, .90);
        Assert.Equal(exit.Events, repeated.Events);
        Assert.Equal(1, repeated.ObservedEntries);
        Assert.Equal(0, repeated.CompleteVisits);
        Assert.Equal(1, repeated.CoverageGaps);
        var partial = Assert.Single(repeated.Events, item => item.Kind == "pit-interrupted");
        Assert.Equal(101, partial.EntrySeconds);
        Assert.Equal(1, partial.StallSeconds);
        Assert.Null(partial.LaneSeconds);
        Assert.Equal(returnInPitLane ? 1 : 0, repeated.Events.Count(item => item.Kind == "pit-exit-only"));

        Step(tracker, 122, .91, pit: true, surface: 2);
        Step(tracker, 123, .92, pit: true, surface: 1);
        Step(tracker, 124, .92, pit: true, surface: 1);
        var recovered = Step(tracker, 125, .94);
        Assert.Equal(2, recovered.ObservedEntries);
        Assert.Equal(1, recovered.CompleteVisits);
        var freshVisit = Assert.Single(recovered.Events, item => item.Kind == "pit-visit");
        Assert.Equal(122, freshVisit.EntrySeconds);
        Assert.Equal(3, freshVisit.LaneSeconds);
        Assert.Equal(125, recovered.StintStartSeconds);
    }

    private static CompetitorStintEntry Step(CompetitorStintTracker tracker, int seconds, double progress,
        bool pit = false, int surface = 3)
    {
        var telemetry = new HistoricalTelemetrySample(
            CapturedAtUtc: DateTimeOffset.UnixEpoch.AddSeconds(seconds), SessionTime: seconds, SessionTick: seconds * 60,
            SessionInfoUpdate: 0, IsOnTrack: false, IsInGarage: false, OnPitRoad: false, PitstopActive: false,
            PlayerCarInPitStall: false, FuelLevelLiters: 0, FuelLevelPercent: 0, FuelUsePerHourKg: 0,
            SpeedMetersPerSecond: 0, Lap: 0, LapCompleted: 0, LapDistPct: 0, LapLastLapTimeSeconds: null,
            LapBestLapTimeSeconds: null, AirTempC: 20, TrackTempCrewC: 30, TrackWetness: 0, WeatherDeclaredWet: false,
            PlayerTireCompound: 0, SessionState: 4, AllCars: [new(7, 4, progress, null, null, 4, 4, 1, surface, pit)]);
        return Assert.Single(tracker.Observe(telemetry, isRace: true).Entries);
    }
}
