using TmrOverlay.App.History;
using TmrOverlay.App.Telemetry;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using TmrOverlay.Core.PitService;
using TmrOverlay.Core.Telemetry.Live;
using TmrOverlay.Core.TrackMaps;
using Xunit;

namespace TmrOverlay.App.Tests.TrackMaps;

public sealed class TrackMapPitRejoinProjectionTests
{
    private const string Build = "2026.12.08.01";
    private const string Rules = "same-raw-rule";
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);
    private static readonly PitServiceRouteAssignment Assignment = new(0.99d, 60d, 25, Rules);

    [Fact]
    public void SelectedFillMovesTheGhostBackAndWrapsAcrossTheLine()
    {
        var timing = Assert.IsType<PitRejoinStopTiming>(PitRejoinStopTiming.From(Route(), Service()));
        var small = Assert.IsType<TrackMapPitRejoinProjection>(Project(10d, [timing]));
        var large = Assert.IsType<TrackMapPitRejoinProjection>(Project(30d, [timing]));

        Assert.Equal(23d, small.TimeToExitSeconds, 6);
        Assert.Equal(0.79d, small.Progress, 6);
        Assert.Equal(33d, large.TimeToExitSeconds, 6);
        Assert.Equal(0.69d, large.Progress, 6);
        Assert.Equal(30d, large.SelectedFuelLiters);
        Assert.Equal(100d, large.ReferenceLapSeconds);
        Assert.Null(small.RangeStartProgress);
    }

    [Fact]
    public void RangeRemainsContiguousAcrossStartFinish()
    {
        var timing = Assert.IsType<PitRejoinStopTiming>(PitRejoinStopTiming.From(Route(), Service()));
        var first = timing with { PitExitProgress = 0.22d };
        var second = timing with { PitExitProgress = 0.24d };
        var result = Assert.IsType<TrackMapPitRejoinProjection>(Project(10d, [first, second]));

        Assert.Equal(0.01d, result.Progress, 6);
        Assert.Equal(-0.01d, result.RangeStartProgress!.Value, 6);
        Assert.Equal(0.01d, result.RangeEndProgress!.Value, 6);
    }

    [Fact]
    public void EffectiveTankRoomAtTheBoxLimitsTheActualFill()
    {
        var timing = Assert.IsType<PitRejoinStopTiming>(PitRejoinStopTiming.From(Route(), Service()));
        var result = Assert.IsType<TrackMapPitRejoinProjection>(
            TrackMapPitRejoinCalculator.Project(0.98d, 58d, 60d, 20d, 3d, 100d, [timing], "measured"));

        Assert.Equal(20d, result.SelectedFuelLiters);
        Assert.Equal(2.5d, result.EstimatedFuelAddedLiters);
        Assert.Equal(17.25d, result.TimeToExitSeconds);
        Assert.Null(TrackMapPitRejoinCalculator.Project(0.96d, 0.1d, 60d, 20d, 3d, 100d, [timing], "measured"));
        Assert.Null(Project(0d, [timing]));
        Assert.Null(Project(20d, []));
    }

    [Fact]
    public void CleanMeasuredFuelOnlyFlowMustBelongToTheSameBoxVisit()
    {
        var route = Route();
        var service = Service();
        Assert.NotNull(PitRejoinStopTiming.From(route, service));
        Assert.Null(PitRejoinStopTiming.From(route, service with { FuelFlowStartedAtUtc = ObservedAt.AddSeconds(7) }));
        Assert.Null(PitRejoinStopTiming.From(route, service with { EntryRawFlags = 0x11 }));
        Assert.Null(PitRejoinStopTiming.From(route, service with { SawRepair = true }));
        Assert.Null(PitRejoinStopTiming.From(route, service with { RequestChangedDuringService = true }));
        Assert.Null(PitRejoinStopTiming.From(route, service with { MaxFrameGapSeconds = 5d }));
        Assert.Null(PitRejoinStopTiming.From(route with { QualificationFlags = ["telemetry-interrupted"] }, service));
        Assert.Null(PitRejoinStopTiming.From(
            route with { PitExit = route.PitExit! with { SessionTimeSeconds = 52d } }, service));
    }

    [Fact]
    public void LiveLookupUsesTheSelectedPitFuelAndHidesUnqualifiedStates()
    {
        var first = Snapshot(10d);
        var source = new CurrentEvidenceSource(CurrentEvidence(first, Build));
        var options = new FuelV2HistoryOptions { ResolvedHistoryRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")) };
        var query = new PitRejoinProjectionQueryService(options, new FuelV2HistoryStore(options), source);

        var small = Assert.IsType<TrackMapPitRejoinProjection>(query.Lookup(first, first.LastUpdatedAtUtc!.Value));
        var second = Snapshot(30d);
        var large = Assert.IsType<TrackMapPitRejoinProjection>(query.Lookup(second, second.LastUpdatedAtUtc!.Value));
        Assert.Equal(10d, small.SelectedFuelLiters);
        Assert.Equal(30d, large.SelectedFuelLiters);
        Assert.True(large.Progress < small.Progress);
        Assert.Contains("current-session", small.Source);

        var uncheckedFuel = Snapshot(30d, flags: 0);
        var tiresAndFuel = Snapshot(30d, flags: 0x1f);
        var closedPits = Snapshot(30d, pitsOpen: false);
        var spectator = Snapshot(30d, focus: 4);
        Assert.Null(query.Lookup(uncheckedFuel, uncheckedFuel.LastUpdatedAtUtc!.Value));
        Assert.Null(query.Lookup(tiresAndFuel, tiresAndFuel.LastUpdatedAtUtc!.Value));
        Assert.Null(query.Lookup(closedPits, closedPits.LastUpdatedAtUtc!.Value));
        Assert.Null(query.Lookup(spectator, spectator.LastUpdatedAtUtc!.Value));
        Assert.Null(query.Lookup(first, first.LastUpdatedAtUtc!.Value.AddSeconds(4)));
    }

    [Theory]
    [InlineData("wrong-build", Rules)]
    [InlineData(Build, "wrong-rule")]
    public void LiveLookupDoesNotReuseTimingFromDifferentBuildOrRule(string build, string rule)
    {
        var snapshot = Snapshot(20d);
        var source = new CurrentEvidenceSource(CurrentEvidence(snapshot, build, rule));
        var options = new FuelV2HistoryOptions { ResolvedHistoryRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")) };
        var query = new PitRejoinProjectionQueryService(options, new FuelV2HistoryStore(options), source);
        Assert.Null(query.Lookup(snapshot, snapshot.LastUpdatedAtUtc!.Value));
    }

    [Fact]
    public async Task ImportedMatchedStopInvalidatesTheEmptyHistoryCache()
    {
        var snapshot = Snapshot(20d);
        var identity = FuelV2CaptureSessionIdentity.From(snapshot, snapshot.CompleteModels().Session);
        var root = Path.Combine(Path.GetTempPath(), $"tmr-rejoin-{Guid.NewGuid():N}");
        var options = new FuelV2HistoryOptions { ResolvedHistoryRoot = root };
        var store = new FuelV2HistoryStore(options);
        var query = new PitRejoinProjectionQueryService(options, store);

        try
        {
            Assert.Null(query.Lookup(snapshot, snapshot.LastUpdatedAtUtc!.Value));
            await store.SaveAsync(new FuelV2HistorySummary
            {
                SourceId = "observed-fuel-only-stop",
                SummaryId = $"sha256-{new string('0', 64)}",
                StartedAtUtc = ObservedAt.AddMinutes(-1),
                FinishedAtUtc = ObservedAt.AddSeconds(40),
                ImportedAtUtc = ObservedAt.AddSeconds(41),
                SourceArtifact = new FuelV2HistorySourceArtifact { Path = "fixture", Sha256 = new string('0', 64) },
                SourceVersions = new FuelV2HistorySourceVersions { CaptureFormatVersion = 7 },
                Scope = new FuelV2HistorySessionScope
                {
                    Combo = new FuelV2HistoryComboIdentity
                    {
                        CarKey = identity.CarKey, TrackKey = identity.TrackLayout.Key,
                        TrackLayoutKey = identity.TrackLayout.Key, TrackLayoutIdentitySource = identity.TrackLayout.Source,
                        SessionKey = identity.SessionFamily
                    },
                    Car = new FuelV2HistoryCarIdentity { CarId = 12 },
                    Track = new FuelV2HistoryTrackIdentity { TrackId = 34, TrackConfigName = "Grand Prix", TrackVersion = "v1" },
                    Session = new FuelV2HistorySessionIdentity { SessionNum = 2, SessionType = "Practice", BuildVersion = Build, DCRuleSet = Rules }
                },
                SessionIntegrity = new FuelV2HistorySessionIntegrity
                {
                    CaptureScope = "session-segment", SessionFamily = "practice",
                    SessionOccurrenceKey = "fixture", SessionOccurrenceVerified = true,
                    ExactCarVerified = true, ExactTrackLayoutVerified = true
                },
                Quality = new FuelV2HistoryQuality { Confidence = "fixture" },
                Evidence = new FuelV2HistoryEvidenceTotals(),
                FuelCapacity = new FuelV2HistoryFuelCapacityFacts { EffectiveSessionCapacitySource = "fixture" },
                LapBudget = new FuelV2HistoryLapBudgetFacts(),
                PitRouteObservations = [Route()],
                StationaryServiceObservations = [Service()]
            }, CancellationToken.None);

            var now = snapshot.LastUpdatedAtUtc!.Value;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            var result = query.Lookup(snapshot, now);
            while (result is null && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(10);
                result = query.Lookup(snapshot, now);
            }

            var forecast = Assert.IsType<TrackMapPitRejoinProjection>(result);
            Assert.StartsWith("matched fuel-only", forecast.Source);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static TrackMapPitRejoinProjection? Project(double liters, IReadOnlyList<PitRejoinStopTiming> timing) =>
        TrackMapPitRejoinCalculator.Project(0.96d, 20d, 80d, liters, 3d, 100d, timing, "measured");

    private static PitServiceRouteObservation Route() => new(
        PitEntry: Checkpoint(0, 0.98d, 20d, onPitRoad: true),
        BoxEntry: Checkpoint(8, 0.99d, 19.5d, onPitRoad: true, inStall: true),
        BoxExit: Checkpoint(19, 0.99d, 39.5d, onPitRoad: true),
        PitExit: Checkpoint(26, 0.02d, 39d, onPitRoad: false),
        Assignment, EntryToBoxSeconds: 8d, BoxToExitSeconds: 7d, EntryToBoxFuelUsedLiters: 0.5d,
        BoxToExitFuelUsedLiters: 0.5d, SampleCount: 27, MaxFrameGapSeconds: 1d, QualificationFlags: []);

    private static PitServiceRouteCheckpoint Checkpoint(int seconds, double progress, double fuel,
        bool onPitRoad, bool inStall = false) => new(ObservedAt.AddSeconds(seconds), ObservedAt.AddSeconds(seconds + 1),
        seconds, seconds, seconds, fuel, progress, onPitRoad, inStall, "normalized local");

    private static PitServiceStationaryServiceObservation Service()
    {
        var tracker = new PitServiceStationaryServiceTracker();
        var request = new PitServiceRequestShape(false, false, false, false, true, false, false, 20d, null);
        for (var i = 0; i <= 11; i++)
        {
            var fuel = 19.5d + Math.Clamp(i - 0.5d, 0d, 10d) * 2d;
            tracker.Track(new PitServiceObservationFrame(ObservedAt.AddSeconds(8 + i), 8 + i,
                IsReliable: true, PlayerCarInPitStall: true, PitstopActive: true, FuelLiters: fuel,
                Request: request, TireSetsUsed: 1, TeamOrLocalFastRepairsUsed: null, RawStatus: 2,
                RawFlags: 0x10, HasRepair: false));
        }

        return tracker.Finish()!;
    }

    private static LiveTelemetrySnapshot Snapshot(double liters, int flags = 0x10, bool pitsOpen = true, int focus = 3)
    {
        var context = new HistoricalSessionContext
        {
            Car = new HistoricalCarIdentity { CarId = 12, DriverCarFuelMaxLiters = 80d },
            Track = new HistoricalTrackIdentity { TrackId = 34, TrackConfigName = "Grand Prix", TrackVersion = "v1" },
            Session = new HistoricalSessionIdentity
            {
                SessionNum = 2, SessionType = "Practice", BuildVersion = Build, DCRuleSet = Rules
            },
            Conditions = new HistoricalSessionInfoConditions(),
            FuelCapacityRules = new HistoricalFuelCapacityRules { DriverCarMaxFuelPercent = 1d },
            PitRouteAssignment = new HistoricalPitRouteAssignment
            {
                DriverPitTrackPct = Assignment.DriverPitTrackPct,
                TrackPitSpeedLimitKph = Assignment.TrackPitSpeedLimitKph,
                TrackNumPitStalls = Assignment.TrackNumPitStalls
            }
        };
        var sample = new HistoricalTelemetrySample(
            CapturedAtUtc: ObservedAt.AddMinutes(6), SessionTime: 360d, SessionTick: 500, SessionInfoUpdate: 2,
            IsOnTrack: true, IsInGarage: false, OnPitRoad: false, PitstopActive: false, PlayerCarInPitStall: false,
            FuelLevelLiters: 20d, FuelLevelPercent: 0.25d, FuelUsePerHourKg: 3d, SpeedMetersPerSecond: 50d,
            Lap: 4, LapCompleted: 3, LapDistPct: 0.96d, LapLastLapTimeSeconds: 100d, LapBestLapTimeSeconds: 100d,
            AirTempC: 20d, TrackTempCrewC: 25d, TrackWetness: 1, WeatherDeclaredWet: false, PlayerTireCompound: 0,
            SessionState: 4, SessionFlags: 4, PlayerCarIdx: 3, FocusCarIdx: focus, FocusLapDistPct: 0.96d,
            PlayerTrackSurface: 3, TeamOnPitRoad: false, PitServiceFlags: flags, PitServiceFuelLiters: liters, PitsOpen: pitsOpen);
        var liveFuel = LiveFuelSnapshot.From(context, sample);
        return LiveTelemetrySnapshot.Empty with
        {
            IsConnected = true, IsCollecting = true, SourceId = "test", StartedAtUtc = ObservedAt.AddMinutes(-1),
            LastUpdatedAtUtc = sample.CapturedAtUtc, Context = context, Combo = HistoricalComboIdentity.From(context),
            LatestSample = sample, Fuel = liveFuel, HasFrameForCurrentContext = true, HasSessionInfoForCurrentCollection = true,
            FuelPerLapWindow = LiveFuelPerLapWindow.Empty with
            {
                AcceptedSampleCount = 3,
                CleanSamples = Enumerable.Range(0, 3)
                    .Select(i => new LiveFuelPerLapAcceptedSample(3d, 1d, 3d, 100d, 100d * i, 100d * (i + 1))).ToArray()
            }
        };
    }

    private static FuelV2CurrentSessionEvidenceSnapshot CurrentEvidence(LiveTelemetrySnapshot snapshot, string build, string rule = Rules)
    {
        var identity = FuelV2CaptureSessionIdentity.From(snapshot, snapshot.CompleteModels().Session);
        var scope = new FuelV2SessionScopeSample(
            new FuelV2ComboScope(identity.CarKey, identity.TrackLayout.Key, identity.SessionFamily),
            new FuelV2CarScope(12, null, null, null, null, null, null, null),
            new FuelV2TrackScope(34, null, null, "Grand Prix", null, "v1"),
            new FuelV2SessionIdentityScope(null, 2, "Practice", null, null, null, null, null, null, null, null, null, build, rule),
            new FuelV2FuelCapacityScope(80d, null, 80d, "test", 1d, null, "test"),
            []);
        return new FuelV2CurrentSessionEvidenceSnapshot(1,
            new FuelV2CurrentSessionEvidence(identity, scope, ObservedAt.AddSeconds(26), [Service()], [Route()]));
    }

    private sealed class CurrentEvidenceSource(FuelV2CurrentSessionEvidenceSnapshot evidence) : IFuelV2CurrentSessionEvidenceSource
    {
        public FuelV2CurrentSessionEvidenceSnapshot GetCurrentSessionEvidenceSnapshot() => evidence;
    }
}
