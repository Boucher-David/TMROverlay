using TmrOverlay.App.Telemetry;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.Telemetry;

public sealed class TireCrossoverDecisionTests
{
    [Fact]
    public void FallingRainWithAnUnchangedWetSurfaceAndOnlyWetTiresStaysOnWatch()
    {
        var decision = TireCrossoverDecision.Evaluate("stable", 29, 0, 0, null);
        Assert.Equal("Watching tire pace", decision.Status);
        Assert.Null(decision.WetMinusSlickSeconds);
        Assert.False(decision.ActionRecommended);
    }

    [Theory]
    [InlineData("drying", -2, 3, "Crossover to slicks observed")]
    [InlineData("wetting", 2, -3, "Crossover to wets observed")]
    public void ConfirmedPaceReversalNeedsSurfaceDirectionAndSustainedEvidence(
        string trend, double previous, double current, string expected)
    {
        var comparison = new TirePaceComparison(current, 2, 2, 0);
        var confirmed = TireCrossoverDecision.Evaluate(trend, 2, 2, 0, null, comparison, previous, paceConfirmed: true);
        var firstLap = TireCrossoverDecision.Evaluate(trend, 2, 2, 0, null, comparison, previous);
        var stableSurface = TireCrossoverDecision.Evaluate("stable", 2, 2, 0, null, comparison, previous, paceConfirmed: true);
        Assert.Equal(expected, confirmed.Status);
        Assert.False(confirmed.ActionRecommended);
        Assert.Equal("Watching tire pace", firstLap.Status);
        Assert.Equal(current > 0 ? "Slicks faster" : "Wets faster", stableSurface.Status);
    }

    [Fact]
    public void SlickOnlySlowdownShowsAnAssessmentAndHistoryShowsOnlyAProjection()
    {
        var noHistory = TireCrossoverDecision.Evaluate("wetting", 0, 8, 0, 2.4);
        var historical = TireCrossoverDecision.Evaluate("wetting", 0, 8, 0, 2.4, projectedWetMinusSlick: -3.6);
        Assert.Equal("Wet option worth assessing", noHistory.Status);
        Assert.Null(noHistory.WetMinusSlickSeconds);
        Assert.Equal("historical_projection", historical.Evidence);
        Assert.Null(historical.NetSecondsSaved);
        Assert.False(historical.ActionRecommended);
    }

    [Theory]
    [InlineData(true, 3.5, "Slick stop favored now")]
    [InlineData(false, -3.5, "Wet stop favored now")]
    public void AStopRequiresKnownRemainingLapsPitWindowAndPositiveNetBenefit(
        bool onWets, double delta, string expected)
    {
        var comparison = new TirePaceComparison(delta, 2, 2, 2);
        var plan = new TireStopComparison(onWets, AlternativeAllowed: true, PitWindowOpen: true, 10, 18);
        var stop = TireCrossoverDecision.Evaluate("stable", 2, 2, 2, null, comparison, paceConfirmed: true, stop: plan);
        Assert.Equal(expected, stop.Status);
        Assert.True(stop.ActionRecommended);
        Assert.Equal(9, stop.NetSecondsSaved!.Value, precision: 6);

        var shortRace = TireCrossoverDecision.Evaluate("stable", 2, 2, 2, null, comparison,
            paceConfirmed: true, stop: plan with { RemainingLaps = 2 });
        Assert.Equal("Stay out on current tires", shortRace.Status);
        Assert.False(shortRace.ActionRecommended);
        Assert.False(TireCrossoverDecision.Evaluate("stable", 2, 2, 2, null, comparison,
            paceConfirmed: true, stop: plan with { PitWindowOpen = false }).ActionRecommended);
    }

    [Fact]
    public void HistoricalProjectionRequiresMultipleCapturesAndExactComparableContext()
    {
        var history = new TirePaceHistory();
        var context = new TirePaceScope(352, "limerock classic", "v1", "gt3-test", "IMSA", "test", 3, 4, "wetting");
        TireCrossoverSessionEvidence Session() => new(
            [new(context, true, 100), new(context, true, 101), new(context, false, 104), new(context, false, 103)], []);
        history.Add("capture-20261213-120000-000", Session());
        Assert.Null(history.Project(context));
        history.Add("capture-20261213-130000-000", Session());
        Assert.Equal(-3, history.Project(context));
        Assert.Null(history.Project(context with { TrackId = 353 }));
        Assert.Null(history.Project(context with { RuleSet = "None" }));
        Assert.Null(history.Project(context with { SurfaceTrend = "drying" }));
    }

    [Fact]
    public void TrackerMeasuresMatchingGreenLapsBeforeCallingAMixedGridPaceAdvantage()
    {
        var now = new DateTimeOffset(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);
        var fixture = SessionPreviewTelemetryFixtures.Build(OverlaySessionKind.Race, now, 1);
        var context = new HistoricalSessionContext
        {
            Car = fixture.Context.Car,
            Track = fixture.Context.Track,
            Session = new HistoricalSessionIdentity { SessionType = "Race" },
            Conditions = fixture.Context.Conditions,
            Drivers = Enumerable.Range(1, 5).Select(id => new HistoricalSessionDriver { CarIdx = id, CarPath = "same-car" }).ToArray()
        };
        var tracker = new TireCrossoverTracker(new TirePaceHistory());
        var template = fixture.Models.Timing.OverallRows[0];

        TireCrossoverReport? SampleAt(double seconds, int flags)
        {
            var compound = new LiveTireCompoundModel(true, LiveModelQuality.Reliable,
                [new(0, "Hard", "H", false), new(1, "Wet", "W", true)], null, null,
                Enumerable.Range(1, 5).Select(id =>
                {
                    var wet = id <= 3 && !(id == 1 && seconds >= 441);
                    return new LiveCarTireCompound(id, wet ? 1 : 0, wet ? "Wet" : "Hard", wet ? "W" : "H", wet, false,
                        id == 1, LiveSignalEvidence.Reliable("CarIdxTireCompound"));
                }).ToArray());
            var rows = Enumerable.Range(1, 5).Select(id =>
            {
                var lapSeconds = id == 1 && seconds >= 450 ? 96 : id <= 3 ? 100 : 103;
                var onPitRoad = id == 1 && seconds is >= 430 and < 450;
                return template with
                {
                    CarIdx = id, LapCompleted = (int)(seconds / lapSeconds),
                    LapDistPct = seconds % lapSeconds / lapSeconds, LastLapTimeSeconds = lapSeconds,
                    OnPitRoad = onPitRoad, TrackSurface = onPitRoad ? 2 : 3, IntervalSecondsToPreviousClassRow = null
                };
            }).ToArray();
            var models = fixture.Models with
            {
                TireCompounds = compound,
                Reference = fixture.Models.Reference with { FocusCarIdx = 1, PlayerCarIdx = 1 },
                Weather = fixture.Models.Weather with { TrackWetness = 5 },
                Timing = fixture.Models.Timing with { OverallRows = rows }
            };
            return tracker.Observe(context, fixture.LatestSample! with
            {
                SessionTime = seconds, SessionState = 4, SessionFlags = flags
            }, models);
        }

        TireCrossoverReport? result = null;
        for (var second = 0; second <= 420; second++)
        {
            result = SampleAt(second, 0x4);
            if (second == 120)
            {
                Assert.Equal("Watching tire pace", result!.Status);
            }
        }
        Assert.Equal("Wets faster", result!.Status);
        Assert.Equal(-3, result.WetMinusSlickSeconds);
        Assert.False(result.ActionRecommended);
        for (var second = 421; second <= 580; second++)
        {
            result = SampleAt(second, 0x4);
            if (second == 470)
            {
                Assert.Equal(0, result!.ConfirmedSwitches);
            }
        }
        Assert.Equal(1, result!.ConfirmedSwitches);
        Assert.Contains(result.Audit!.Laps, lap => lap.CarIdx == 1 && !lap.Wet && lap.VerifiedSwitch);
        Assert.Null(SampleAt(581, 0x4000));
    }
}
