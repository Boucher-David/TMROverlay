using TmrOverlay.App.History;
using TmrOverlay.App.Overlays.BrowserSources;
using TmrOverlay.App.Overlays.FuelCalculator;
using TmrOverlay.App.Overlays.SimpleTelemetry;
using TmrOverlay.App.Tests.Fuel.V2;
using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;
using Xunit.Abstractions;

namespace TmrOverlay.App.Tests.Fuel;

public sealed class FuelSavingOverlayPresentationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(5d, "1.67 laps")]
    [InlineData(26d, "8.67 laps")]
    [InlineData(28.4d, "9.47 laps")]
    [InlineData(30d, "10.00 laps")]
    public void V2_PresentsObservedBurnAndRangeWithoutPromotingSavingOrPitAdvice(double fuel, string expectedRange)
    {
        var snapshot = RaceSnapshot(fuel, includeCleanLaps: true);
        var now = snapshot.LastUpdatedAtUtc!.Value;
        var presenter = FuelV2OverlayViewModel.From(snapshot, "Metric", now);
        var response = BrowserModel(snapshot, enableV2: true);
        var rows = presenter.Overlay.MetricSections.SelectMany(section => section.Rows).ToArray();
        Assert.Equal(5, snapshot.FuelPerLapWindow.AcceptedSampleCount);
        var usage = Assert.Single(rows, row => row.Label == "Fuel/Lap");
        var range = Assert.Single(rows, row => row.Label == "Range");
        var level = Assert.Single(rows, row => row.Label == "Fuel");

        AssertSegment(level, "Current", FormattableString.Invariant($"{fuel:0.0} L"), SimpleTelemetryTone.Info);
        AssertSegment(usage, "Last", "3.0 L/lap", SimpleTelemetryTone.Info);
        AssertSegment(usage, "Min", "2.8 L/lap", SimpleTelemetryTone.Info);
        AssertSegment(usage, "History", "--", SimpleTelemetryTone.Waiting);
        AssertSegment(range, "Last", expectedRange, SimpleTelemetryTone.Info);
        Assert.Equal("fuel range", presenter.Overlay.Status);
        Assert.All(rows, row => Assert.DoesNotContain(row.Segments,
            segment => segment.Tone is SimpleTelemetryTone.Success or SimpleTelemetryTone.Warning or SimpleTelemetryTone.Error));
        AssertNoV2Advice(response);
        Assert.Equal(presenter.Overlay.MetricSections.Select(section => section.Title),
            response.MetricSections!.Select(section => section.Title));
        foreach (var section in presenter.Overlay.MetricSections)
        {
            var browserSection = Assert.Single(response.MetricSections!, item => item.Title == section.Title);
            foreach (var row in section.Rows)
            {
                var browserRow = Assert.Single(browserSection.Rows, item => item.Label == row.Label);
                Assert.Equal(row.Segments.Select(segment => (segment.Label, segment.Value, segment.Tone.ToString().ToLowerInvariant())),
                    browserRow.Segments!.Select(segment => (segment.Label, segment.Value, segment.Tone)));
            }
        }

        output.WriteLine($"V2 {fuel:0.0} L, Last 3.0 L/lap, Min 2.8 L/lap, range {expectedRange}, pit/target advice hidden");
    }

    [Fact]
    public void V1AndV2_NoCleanLapsOrHistory_SlowLapFuelDoesNotBecomeAdvice()
    {
        var snapshot = RaceSnapshot(5d, includeCleanLaps: false);
        var now = snapshot.LastUpdatedAtUtc!.Value;
        var v2 = FuelV2OverlayViewModel.From(snapshot, "Metric", now);
        Assert.Empty(snapshot.FuelPerLapWindow.CleanSamples);
        Assert.DoesNotContain(v2.Overlay.MetricSections, section => section.Title is "Fuel Usage" or "Fuel Range");
        AssertSegment(Assert.Single(v2.Overlay.Rows, row => row.Label == "Fuel"), "Current", "5.0 L", SimpleTelemetryTone.Info);
        AssertNoV2Advice(BrowserModel(snapshot, enableV2: true));

        var history = SessionHistoryLookupResult.Empty(snapshot.Combo);
        var strategy = FuelStrategyCalculator.From(snapshot, history);
        Assert.Null(strategy.FuelPerLapLiters);
        Assert.Null(strategy.AdditionalFuelNeededLiters);
        var v1 = FuelCalculatorViewModel.From(strategy, history, showAdvice: true, unitSystem: "Metric", maximumRows: 8);
        Assert.Equal("calculating strategy", v1.Status);
        Assert.DoesNotContain(v1.MetricSections, section => section.Title == "Stint Targets");
        AssertSegment(Assert.Single(v1.MetricSections.SelectMany(section => section.Rows), row => row.Label == "Fuel"),
            "Need", "Calculating", SimpleTelemetryTone.Waiting);
        var browserV1 = BrowserModel(snapshot, enableV2: false);
        Assert.Equal("unavailable", browserV1.FuelStrategyEvidence!.AdditionalFuelNeedState);
        Assert.DoesNotContain(browserV1.MetricSections!, section => section.Title == "Stint Targets");
        output.WriteLine("Only caution and out-lap inputs: V2 burn/range sections absent; V1 fuel Need remains Calculating.");
    }

    [Theory]
    [InlineData(5d, "1.67 laps", true)]
    [InlineData(26d, "8.67 laps", true)]
    [InlineData(28.4d, "9.47 laps", true)]
    [InlineData(30d, "10.00 laps", true)]
    [InlineData(26d, "8.67 laps", false)]
    public void ExactHistory_CanExplainRangeButDoesNotOverrideCurrentEvidenceOrPromoteAdvice(
        double fuel, string expectedHistoricalRange, bool includeCleanLaps)
    {
        var snapshot = RaceSnapshot(fuel, includeCleanLaps);
        var history = V2History(snapshot);
        var v2 = FuelV2OverlayViewModel.From(snapshot, "Metric", snapshot.LastUpdatedAtUtc!.Value, normalHistory: history);
        var usage = Assert.Single(v2.Overlay.Rows, row => row.Label == "Fuel/Lap");
        var range = Assert.Single(v2.Overlay.Rows, row => row.Label == "Range");
        AssertSegment(usage, "History", "3.0 L/lap", SimpleTelemetryTone.Modeled);
        AssertSegment(range, "History", expectedHistoricalRange, SimpleTelemetryTone.Modeled);
        AssertSegment(usage, "Min", includeCleanLaps ? "2.8 L/lap" : "--",
            includeCleanLaps ? SimpleTelemetryTone.Info : SimpleTelemetryTone.Waiting);
        Assert.DoesNotContain(v2.Overlay.MetricSections, section => section.Title == "Stint Targets");
        Assert.All(v2.Overlay.Rows, row => Assert.DoesNotContain(row.Segments,
            segment => segment.Label is "Need" or "Stops" or "Target" or "Save" or "Add"));

        var v1History = V1History(snapshot);
        var v1 = FuelStrategyCalculator.From(snapshot, v1History);
        Assert.Equal(2.5d, v1.FuelPerLapMinimumLiters);
        var v1Presenter = FuelCalculatorViewModel.From(v1, v1History, showAdvice: true, unitSystem: "Metric", maximumRows: 8);
        if (!includeCleanLaps)
        {
            Assert.Equal("calculating strategy", v1Presenter.Status);
            Assert.DoesNotContain(v1Presenter.MetricSections, section => section.Title == "Stint Targets");
        }
        else
        {
            var withoutHistory = FuelStrategyCalculator.From(snapshot, SessionHistoryLookupResult.Empty(snapshot.Combo));
            Assert.Equal(withoutHistory.PlannedStopCount, v1.PlannedStopCount);
            Assert.Equal(withoutHistory.AdditionalFuelNeededLiters, v1.AdditionalFuelNeededLiters);
        }

        output.WriteLine($"Exact historical bounds 2.5–3.0 L/lap, budget {fuel / FuelSavingEvidence.RemainingLaps:0.00} L/lap, prior range {expectedHistoricalRange}, clean laps={includeCleanLaps}.");
    }

    [Theory]
    [MemberData(nameof(FuelEnduranceCheckpoint.Cases), MemberType = typeof(FuelEnduranceCheckpoint))]
    public void EnduranceFuelDisplay_DistinguishesTimedDistanceFromCurrentTankRange(int hours, string phase)
    {
        var checkpoint = FuelEnduranceCheckpoint.At(hours, phase, paceSeconds: 90d);
        var fuel = phase switch { "early" => 50d, "mid" => 39d, _ => 26d };
        var snapshot = RaceSnapshot(fuel, includeCleanLaps: true, checkpoint);
        var liveComposition = FuelV2LiveSnapshotComposer.From(snapshot);
        var remaining = Assert.IsType<int>(liveComposition.LapBudget.PrimaryLapsRemaining);
        Assert.Equal(LiveRaceLapBudgetSource.TimedLiveClock, liveComposition.LapBudget.ProjectionSource);
        Assert.True(remaining > 0);
        var expectedRange = FormattableString.Invariant($"{fuel / 3d:0.00} laps");

        var browserV2 = BrowserModel(snapshot, enableV2: true);
        AssertNoV2Advice(browserV2);
        var browserLaps = Assert.Single(browserV2.MetricSections!, section => section.Title == "Race Information").Rows.Single();
        Assert.Equal($"{remaining} laps", Assert.Single(browserLaps.Segments!, cell => cell.Label == "Remain").Value);
        var browserRange = Assert.Single(browserV2.MetricSections!, section => section.Title == "Fuel Range").Rows.Single();
        Assert.Equal(expectedRange, Assert.Single(browserRange.Segments!, cell => cell.Label == "Last").Value);

        var now = snapshot.LastUpdatedAtUtc!.Value;
        var withoutHistory = FuelV2OverlayViewModel.From(snapshot, "Metric", now);
        var withHistory = FuelV2OverlayViewModel.From(snapshot, "Metric", now, normalHistory: V2History(snapshot));
        AssertSegment(Assert.Single(withoutHistory.Overlay.Rows, row => row.Label == "Range"), "History", "--", SimpleTelemetryTone.Waiting);
        AssertSegment(Assert.Single(withHistory.Overlay.Rows, row => row.Label == "Range"), "History", expectedRange, SimpleTelemetryTone.Modeled);
        AssertSegment(Assert.Single(withHistory.Overlay.Rows, row => row.Label == "Range"), "Last", expectedRange, SimpleTelemetryTone.Info);
        AssertSegment(Assert.Single(withHistory.Overlay.Rows, row => row.Label == "Laps"), "Remain",
            $"{remaining} laps", liveComposition.LapBudget.CanDriveFuelAdvice ? SimpleTelemetryTone.Info : SimpleTelemetryTone.Waiting);
        Assert.DoesNotContain(withHistory.Overlay.MetricSections, section => section.Title == "Stint Targets");

        var noHistory = SessionHistoryLookupResult.Empty(snapshot.Combo);
        var legacy = FuelStrategyCalculator.From(snapshot, noHistory);
        var legacyWithHistory = FuelStrategyCalculator.From(snapshot, V1History(snapshot));
        Assert.True(legacy.RaceLapsRemaining > 0);
        Assert.Equal(legacy.RaceLapsRemaining, legacyWithHistory.RaceLapsRemaining);
        Assert.Equal(legacy.AdditionalFuelNeededLiters, legacyWithHistory.AdditionalFuelNeededLiters);
        Assert.Equal(legacy.PlannedStopCount, legacyWithHistory.PlannedStopCount);
        var legacyBrowser = BrowserModel(snapshot, enableV2: false);
        Assert.Equal(legacy.AdditionalFuelNeededLiters > 0.1d ? "measured" : "not-needed",
            legacyBrowser.FuelStrategyEvidence!.AdditionalFuelNeedState);

        output.WriteLine(
            $"Fuel display {hours}h {phase}: V2 {remaining} timed laps left and {expectedRange} in the tank; "
            + $"V1 {legacy.RaceLapsRemaining:0.00} laps left, {legacy.PlannedStopCount} stops, {legacy.AdditionalFuelNeededLiters:0.00} L need. "
            + "History added a modeled range cell and did not alter live burn, timed distance, or V1 need.");
    }

    [Theory]
    [InlineData(2d, 1, 28d, false)]
    [InlineData(5d, 1, 25d, false)]
    [InlineData(26d, 1, 4d, false)]
    [InlineData(28.4d, 1, 1.6d, true)]
    [InlineData(29.9652d, 1, 0.0348d, true)]
    [InlineData(30d, 0, 0d, true)]
    public void V1_StopAndNeedCellsKeepTheFirstStintReachable(
        double fuel, int expectedStops, double expectedNeed, bool supportsObservedNoStop)
    {
        var snapshot = RaceSnapshot(fuel, includeCleanLaps: true);
        var remaining = FuelSavingEvidence.RemainingLaps;
        var greenLaps = snapshot.FuelPerLapWindow.CleanSamples;
        const double normalPace = 90d;
        const double pitTimeLoss = 28d;
        Assert.Equal(supportsObservedNoStop, greenLaps.Any(lap =>
            lap.FuelPerLapLiters * remaining <= fuel + 0.000001d
            && lap.ElapsedSeconds * remaining <= normalPace * remaining + pitTimeLoss));

        var history = SessionHistoryLookupResult.Empty(snapshot.Combo);
        var strategy = FuelStrategyCalculator.From(snapshot, history);
        Assert.Equal(3d, strategy.FuelPerLapLiters);
        Assert.Equal(expectedStops, strategy.PlannedStopCount);
        Assert.Equal(expectedNeed, Assert.IsType<double>(strategy.AdditionalFuelNeededLiters), precision: 6);

        var native = FuelCalculatorViewModel.From(strategy, history, showAdvice: true, unitSystem: "Metric", maximumRows: 8);
        var browser = BrowserModel(snapshot, enableV2: false);
        var raceRows = Assert.Single(native.MetricSections, section => section.Title == "Race Information").Rows;
        var browserRows = Assert.Single(browser.MetricSections!, section => section.Title == "Race Information").Rows;
        var need = expectedNeed switch
        {
            0d => "Covered",
            < 0.05d => "<0.1 L",
            _ => FormattableString.Invariant($"+{expectedNeed:0.0} L")
        };
        var needTone = expectedNeed > 0d ? SimpleTelemetryTone.Warning : SimpleTelemetryTone.Success;
        AssertSegment(Assert.Single(raceRows, row => row.Label == "Fuel"), "Need", need, needTone);
        AssertSegment(Assert.Single(raceRows, row => row.Label == "Plan"), "Stops", expectedStops.ToString(System.Globalization.CultureInfo.InvariantCulture), SimpleTelemetryTone.Info);
        var browserNeed = Assert.Single(Assert.Single(browserRows, row => row.Label == "Fuel").Segments!, segment => segment.Label == "Need");
        Assert.Equal(need, browserNeed.Value);
        Assert.Equal(needTone.ToString().ToLowerInvariant(), browserNeed.Tone);
        Assert.Equal(expectedNeed > 0d ? "measured" : "not-needed", browser.FuelStrategyEvidence!.AdditionalFuelNeedState);

        if (fuel <= 5d)
        {
            var first = strategy.Stints.First();
            var reachableWholeLaps = (int)Math.Floor(fuel / 3d);
            Assert.Equal(reachableWholeLaps, first.TargetLaps);
            Assert.Equal(remaining, strategy.Stints.Sum(stint => stint.TargetLaps));
            Assert.Contains(greenLaps, lap => lap.FuelPerLapLiters * reachableWholeLaps <= fuel);
            var firstDisplay = Assert.Single(native.MetricSections, section => section.Title == "Stint Targets").Rows.First();
            AssertSegment(firstDisplay, "Laps", reachableWholeLaps == 0 ? "Pit due" : "1 lap",
                reachableWholeLaps == 0 ? SimpleTelemetryTone.Warning : SimpleTelemetryTone.Info);
        }

        output.WriteLine($"V1 {fuel:0.0} L, independent observed no-stop={supportsObservedNoStop}, modeled stops={expectedStops}, displayed need={need}");
    }

    private static void AssertNoV2Advice(BrowserOverlayDisplayModel model)
    {
        Assert.True(model.ShouldRender);
        Assert.Equal("metrics", model.BodyKind);
        Assert.Equal("unavailable", model.FuelStrategyEvidence!.AdditionalFuelNeedState);
        Assert.True(model.FuelStrategyEvidence.SuccessCopyRequiresMeasuredNeed);
        Assert.DoesNotContain(model.MetricSections!, section => section.Title == "Stint Targets");
        Assert.All(model.MetricSections!.SelectMany(section => section.Rows), row =>
            Assert.DoesNotContain(row.Segments!, segment => segment.Label is "Need" or "Stops" or "Target" or "Save" or "Add"));
    }

    private static void AssertSegment(SimpleTelemetryRowViewModel row, string label, string value, SimpleTelemetryTone tone)
    {
        var segment = Assert.Single(row.Segments, segment => segment.Label == label);
        Assert.Equal(value, segment.Value);
        Assert.Equal(tone, segment.Tone);
    }

    private static BrowserOverlayDisplayModel BrowserModel(LiveTelemetrySnapshot snapshot, bool enableV2)
    {
        var history = new SessionHistoryQueryService(new SessionHistoryOptions
        {
            Enabled = false,
            ResolvedUserHistoryRoot = Path.GetTempPath(),
            ResolvedBaselineHistoryRoot = Path.GetTempPath()
        });
        var settings = new ApplicationSettings();
        settings.GetOrAddOverlay("fuel-calculator", 503, 500).Enabled = true;
        var factory = new BrowserOverlayModelFactory(history, fuelV2OverlayOptions: new FuelV2OverlayOptions(enableV2));
        Assert.True(factory.TryBuild("fuel-calculator", snapshot, settings, snapshot.LastUpdatedAtUtc!.Value, out var response));
        return response.Model;
    }

    private static FuelV2HistoryNormalBurnSelection V2History(LiveTelemetrySnapshot snapshot) => new(
        FuelV2HistoryNormalBurnSelectionStatus.Selected,
        FuelSavingEvidence.ExactHistoryNormal,
        SelectedSessionFamily: "race",
        Detail: "classified same car/layout race history",
        ClassifiedSessionCount: 3,
        LearningEligibleSessionCount: 3,
        AcceptedLapBurnSampleCount: 12,
        AggregateUpdatedAtUtc: snapshot.LastUpdatedAtUtc?.AddDays(-2),
        CanSeedPlan: true,
        CanDriveAdvice: false);

    private static SessionHistoryLookupResult V1History(LiveTelemetrySnapshot snapshot) => new(
        snapshot.Combo,
        UserAggregate: new HistoricalSessionAggregate
        {
            FuelPerLapLiters = new RunningHistoricalMetric { SampleCount = 12, Mean = 3d, Minimum = 2.5d, Maximum = 3d }
        },
        BaselineAggregate: null);

    private static LiveTelemetrySnapshot RaceSnapshot(
        double fuel, bool includeCleanLaps, FuelEnduranceCheckpoint? checkpoint = null)
    {
        var window = FuelSavingEvidence.ObserveLaps(includeCleanLaps, includeSlowLaps: true);
        var session = new HistoricalSessionContext
        {
            Car = new HistoricalCarIdentity { CarPath = "saving-fixture-car", DriverCarFuelMaxLiters = 65d },
            Track = new HistoricalTrackIdentity { TrackName = "saving-fixture-track", TrackConfigName = "full" },
            Session = checkpoint?.SessionIdentity ?? new HistoricalSessionIdentity { SessionType = "Race" },
            Conditions = new HistoricalSessionInfoConditions(),
            DriverCarIdx = 10,
            Drivers = [new HistoricalSessionDriver { CarIdx = 10, IsSpectator = false }],
            FuelCapacityRules = new HistoricalFuelCapacityRules
            {
                DriverCarMaxFuelPercent = 1d,
                CarClassMaxFuelPercent = 1d
            }
        };
        var combo = HistoricalComboIdentity.From(session);
        var fuelSnapshot = LiveFuelSnapshot.Unavailable with
        {
            HasValidFuel = true,
            Source = "synthetic raw laps and live fuel",
            FuelLevelLiters = fuel,
            FuelPerLapLiters = window.Last?.FuelPerLapLiters ?? 0.5d,
            Confidence = includeCleanLaps ? "measured-green-lap" : "instantaneous-estimate",
            MeasuredFuelPerLapSampleCount = window.AcceptedSampleCount
        };
        return LiveTelemetrySnapshot.Empty with
        {
            IsConnected = true,
            IsCollecting = true,
            LastUpdatedAtUtc = FuelSavingEvidence.RaceTime.AddSeconds(checkpoint?.ElapsedSeconds ?? 3600d),
            Sequence = 1,
            Context = session,
            Combo = combo,
            Fuel = fuelSnapshot,
            FuelPerLapWindow = window,
            HasFrameForCurrentContext = true,
            HasSessionInfoForCurrentCollection = true,
            Models = LiveRaceModels.Empty with
            {
                Session = checkpoint?.Session ?? LiveSessionModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    Combo = combo,
                    SessionType = "Race",
                    SessionState = 4,
                    SessionLapsRemain = FuelSavingEvidence.RemainingLaps
                },
                DriverDirectory = LiveDriverDirectoryModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    PlayerCarIdx = 10,
                    FocusCarIdx = 10
                },
                RaceEvents = LiveRaceEventModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    IsOnTrack = true
                },
                Reference = LiveReferenceModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    PlayerCarIdx = 10,
                    FocusCarIdx = 10,
                    FocusIsPlayer = true,
                    IsOnTrack = true
                },
                FuelPit = LiveFuelPitModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    Fuel = fuelSnapshot
                },
                RaceProgress = LiveRaceProgressModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    StrategyCarProgressLaps = checkpoint?.LocalProgress ?? 14d,
                    OverallLeaderProgressLaps = checkpoint?.LeaderProgress,
                    RacePaceSeconds = 90d,
                    RacePaceSource = checkpoint is null ? "live green laps" : "rolling overall leader pace",
                    RaceLapsRemaining = checkpoint is null ? FuelSavingEvidence.RemainingLaps : null,
                    RaceLapsRemainingSource = checkpoint is null ? "session laps remain" : "timed checkpoint"
                }
            }
        };
    }
}
