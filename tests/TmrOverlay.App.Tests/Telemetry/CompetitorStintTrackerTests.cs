using TmrOverlay.App.Telemetry;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.Telemetry;

public sealed class CompetitorStintTrackerTests
{
    private static readonly HistoricalTelemetrySample Sample = SessionPreviewTelemetryFixtures
        .Build(OverlaySessionKind.Race, DateTimeOffset.UtcNow, 1).LatestSample!;

    [Fact]
    public void CompletePitVisitKeepsLaneAndStallTimeAndClearsTheStintAtExit()
    {
        var tracker = new CompetitorStintTracker();
        Step(tracker, 100, Car(4, .88));
        Step(tracker, 101, Car(4, .90, pit: true, surface: 2));
        Step(tracker, 102, Car(4, .91, pit: true, surface: 1));
        Step(tracker, 103, Car(4, .91, pit: true, surface: 1));
        Step(tracker, 104, Car(4, .93, pit: true, surface: 2));
        var entry = Assert.Single(Step(tracker, 105, Car(4, .94)).Entries);

        Assert.Equal(1, entry.ObservedEntries);
        Assert.Equal(1, entry.CompleteVisits);
        Assert.Equal(105, entry.StintStartSeconds);
        var visit = Assert.Single(entry.Events);
        Assert.Equal("pit-visit", visit.Kind);
        Assert.Equal(101, visit.EntrySeconds);
        Assert.Equal(4, visit.LaneSeconds);
        Assert.Equal(1, visit.StallSeconds);
    }

    [Fact]
    public void LateObservationAndWorldDisappearanceCannotBecomeCompleteVisits()
    {
        var tracker = new CompetitorStintTracker();
        Step(tracker, 100, Car(4, .91, pit: true, surface: 1));
        var late = Assert.Single(Step(tracker, 101, Car(4, .93)).Entries);
        Assert.Equal("pit-exit-only", Assert.Single(late.Events).Kind);
        Step(tracker, 102, Car(4, .94, pit: true, surface: 2));
        Step(tracker, 103, Car(4, .95, pit: true, surface: 1));
        var interrupted = Assert.Single(Step(tracker, 104, Car(-1, -1, surface: -1)).Entries);
        Assert.Contains(interrupted.Events, item => item.Kind == "pit-interrupted" && item.LaneSeconds is null);
        Assert.False(interrupted.Current);

        var resumed = Assert.Single(Step(tracker, 105, Car(4, .95)).Entries);
        Assert.Equal(0, resumed.CompleteVisits);
        Assert.Equal(1, resumed.CoverageGaps);
        Assert.Null(resumed.StintStartSeconds);
    }

    [Fact]
    public void PassageWithoutAStallPreservesTheObservedStint()
    {
        var tracker = new CompetitorStintTracker();
        Step(tracker, 100, Car(0, .89), phase: 3);
        Step(tracker, 101, Car(0, .91));
        Step(tracker, 102, Car(0, .93, pit: true, surface: 2));
        var entry = Assert.Single(Step(tracker, 103, Car(0, .95)).Entries);
        Assert.Equal("pit-through", Assert.Single(entry.Events).Kind);
        Assert.Equal(101, entry.StintStartSeconds);
        Assert.Equal(1, entry.CompleteVisits);
    }

    [Fact]
    public void LapCautionAndCheckeredUsePerEntryEvidenceAcrossCameraChanges()
    {
        var tracker = new CompetitorStintTracker();
        Step(tracker, 100, Car(0, .85), phase: 3);
        Step(tracker, 101, Car(0, .90));
        Step(tracker, 102, Car(0, .96), caution: true, focus: 10);
        var entry = Assert.Single(Step(tracker, 103, Car(1, .01, lastLap: 83.2), focus: 12).Entries);
        var lap = Assert.Single(entry.Events);
        Assert.Equal("lap", lap.Kind);
        Assert.Equal(83.2, lap.LapSeconds);
        Assert.True(lap.Caution);
        Assert.Equal(1, entry.ObservedStintLaps);
        Assert.Equal(1, entry.ObservedCautionSeconds);

        entry = Assert.Single(Step(tracker, 104, Car(1, .02) with { SessionFlags = LiveRaceControlFlags.Checkered }, phase: 5).Entries);
        Assert.True(entry.Checkered);
        Assert.Equal("checkered", entry.Events[^1].Kind);
    }

    [Fact]
    public void TimeGapPreventsCrossingInferenceAndRestartClearsThePriorRaceEpoch()
    {
        var tracker = new CompetitorStintTracker();
        var initial = Step(tracker, 500, Car(4, .97));
        var gap = Step(tracker, 931, Car(6, .07));
        var gapEvents = Assert.Single(gap.Entries).Events;
        Assert.Collection(gapEvents,
            lost => { Assert.Equal("coverage-gap", lost.Kind); Assert.Equal(500, lost.SessionSeconds); },
            recovered => { Assert.Equal("coverage-resumed", recovered.Kind); Assert.Equal(931, recovered.SessionSeconds); });
        var restarted = Step(tracker, 5, Car(0, .01));
        Assert.NotEqual(initial.Epoch, restarted.Epoch);
        Assert.Empty(Assert.Single(restarted.Entries).Events);
    }

    private static HistoricalCarProximity Car(int lap, double progress, bool pit = false, int surface = 3,
        double? lastLap = null) => new(5, lap, progress, null, null, 2, 1, 2, surface, pit, LastLapTimeSeconds: lastLap);

    private static CompetitorStintSnapshot Step(CompetitorStintTracker tracker, double seconds,
        HistoricalCarProximity car, int phase = 4, bool caution = false, int focus = 5) => tracker.Observe(Sample with
    {
        SessionTime = seconds, SessionState = phase, SessionFlags = caution ? 0x00004000 : 0,
        FocusCarIdx = focus, AllCars = [car]
    }, isRace: true);
}
