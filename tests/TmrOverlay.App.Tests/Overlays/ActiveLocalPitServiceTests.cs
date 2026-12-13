using TmrOverlay.App.History;
using TmrOverlay.App.Overlays.BrowserSources;
using TmrOverlay.App.Overlays.FuelCalculator;
using TmrOverlay.App.Overlays.PitService;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class ActiveLocalPitServiceTests
{
    private const int PlayerCarIdx = 36;
    private const int SpectatedCarIdx = 0;
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 19, 53, 4, TimeSpan.Zero);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FuelAndPitServiceDisplay_KeepTheLocalStopVisibleAfterFocusChanges(bool fuelV2)
    {
        // Values from the first and last off-camera frames of the BMW M2 Lime Rock stop.
        var first = ActiveStop(79.43417358398438d);
        var last = ActiveStop(86.53412628173828d);
        var factory = CreateBrowserFactory(fuelV2);
        var earlyFuel = BrowserModel(factory, "fuel-calculator", first);
        var lateFuel = BrowserModel(factory, "fuel-calculator", last);
        Assert.True(earlyFuel.ShouldRender);
        Assert.True(lateFuel.ShouldRender);
        Assert.Contains("local pit service", lateFuel.Status, StringComparison.Ordinal);
        Assert.Equal("79.4 L", Segment(earlyFuel, "Current").Value);
        Assert.Equal("86.5 L", Segment(lateFuel, "Current").Value);
        Assert.DoesNotContain(lateFuel.MetricSections!, section => section.Title == "Race Information");
        Assert.DoesNotContain(lateFuel.Metrics, row => row.Label is "Plan" or "Fuel to finish");

        var earlyRange = fuelV2 ? earlyFuel.Metrics.Single(row => row.Label == "Range").Value : Segment(earlyFuel, "Est. range").Value;
        var lateRange = fuelV2 ? lateFuel.Metrics.Single(row => row.Label == "Range").Value : Segment(lateFuel, "Est. range").Value;
        Assert.NotEqual(earlyRange, lateRange);

        var pit = BrowserModel(factory, "pit-service", last);
        Assert.True(pit.ShouldRender);
        var fuelRequest = Assert.Single(pit.Metrics, row => row.Label == "Fuel request");
        Assert.Equal("90.0 L", Assert.Single(fuelRequest.Segments, segment => segment.Label == "Selected").Value);
        Assert.Equal("RED - service active", Assert.Single(pit.Metrics, row => row.Label == "Release").Value);
        Assert.NotEmpty(PitServiceOverlayViewModel.From(last, Now, "Metric").Rows);
        Assert.True(LiveLocalStrategyContext.ForOverlayDisplay(
            last, Now, FuelCalculatorOverlayDefinition.Definition, fuelV2).IsActiveLocalPitService);
        Assert.True(LiveLocalStrategyContext.ForOverlayDisplay(
            last, Now, PitServiceOverlayDefinition.Definition).IsActiveLocalPitService);
        Assert.False(LiveLocalStrategyContext.ForFuelCalculator(last, Now).IsAvailable);
        Assert.False(LiveLocalStrategyContext.ForFuelV2FactualLocalContext(last, Now).IsAvailable);
        Assert.False(LiveLocalStrategyContext.ForPitService(last, Now).IsAvailable);
        Assert.False(LiveLocalStrategyContext.ForRequirement(last, Now, OverlayContextRequirement.LocalPlayerInCarOrPit).IsAvailable);
        Assert.False(LiveLocalStrategyContext.ForRequirement(last, Now, OverlayContextRequirement.LocalPlayerInCar).IsAvailable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfirmedLocalPitService_WithoutBurnEvidence_ShowsOnlyCurrentFuel(bool fuelV2)
    {
        var snapshot = ActiveStop(79.4d);
        snapshot = snapshot with
        {
            Fuel = LiveFuelSnapshot.From(snapshot.Context, snapshot.LatestSample!),
            FuelPerLapWindow = LiveFuelPerLapWindow.Empty
        };
        var model = BrowserModel(CreateBrowserFactory(fuelV2), "fuel-calculator", snapshot);

        Assert.True(model.ShouldRender);
        Assert.Equal("79.4 L", Segment(model, "Current").Value);
        Assert.DoesNotContain(model.Metrics, row => row.Label == "Range");
        Assert.DoesNotContain(model.Metrics.SelectMany(row => row.Segments), segment => segment.Label == "Est. range");
    }

    [Theory]
    [InlineData("spectator")]
    [InlineData("unknown-role")]
    [InlineData("mismatched-session-driver")]
    [InlineData("on-pit-road-only")]
    [InlineData("no-player-car-on-track")]
    [InlineData("missing-player-car-on-track")]
    [InlineData("no-stall")]
    [InlineData("service-ended")]
    [InlineData("garage")]
    [InlineData("no-fuel")]
    [InlineData("stale-frame")]
    [InlineData("prior-session-frame")]
    [InlineData("prior-collection-metadata")]
    public void ActivePitGate_HidesWhenCorroboratingEvidenceIsMissing(string missing)
    {
        var baseline = ActiveStop(79.4d);
        var sample = baseline.LatestSample!;
        var snapshot = missing switch
        {
            "spectator" => baseline with { Context = Context(PlayerCarIdx, isSpectator: true) },
            "unknown-role" => baseline with { Context = Context(PlayerCarIdx, isSpectator: null) },
            "mismatched-session-driver" => baseline with { Context = Context(SpectatedCarIdx, isSpectator: false) },
            "on-pit-road-only" => baseline with { LatestSample = sample with { PlayerCarInPitStall = false, PitstopActive = false } },
            "no-player-car-on-track" => baseline with { LatestSample = sample with { IsOnTrackCar = false } },
            "missing-player-car-on-track" => baseline with { LatestSample = sample with { IsOnTrackCar = null } },
            "no-stall" => baseline with { LatestSample = sample with { PlayerCarInPitStall = false } },
            "service-ended" => baseline with { LatestSample = sample with { PitstopActive = false } },
            "garage" => baseline with { LatestSample = sample with { IsGarageVisible = true } },
            "no-fuel" => baseline with { LatestSample = sample with { FuelLevelLiters = double.NaN } },
            "stale-frame" => baseline with { LatestSample = sample with { CapturedAtUtc = Now.AddSeconds(-3) } },
            "prior-session-frame" => baseline with { HasFrameForCurrentContext = false },
            "prior-collection-metadata" => baseline with { HasSessionInfoForCurrentCollection = false },
            _ => throw new ArgumentOutOfRangeException(nameof(missing))
        };

        Assert.False(BrowserModel(CreateBrowserFactory(false), "fuel-calculator", snapshot).ShouldRender);
        Assert.False(BrowserModel(CreateBrowserFactory(true), "fuel-calculator", snapshot).ShouldRender);
        Assert.False(BrowserModel(CreateBrowserFactory(false), "pit-service", snapshot).ShouldRender);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ViewingAnotherCar_WithNoLocalPitActivity_RemainsHidden(bool fuelV2)
    {
        var snapshot = ActiveStop(0d);
        snapshot = snapshot with
        {
            LatestSample = snapshot.LatestSample! with
            {
                IsOnTrackCar = false,
                OnPitRoad = false,
                PlayerCarInPitStall = false,
                PitstopActive = false,
                PlayerTrackSurface = -1
            }
        };
        Assert.False(BrowserModel(CreateBrowserFactory(fuelV2), "fuel-calculator", snapshot).ShouldRender);
        Assert.False(BrowserModel(CreateBrowserFactory(fuelV2), "pit-service", snapshot).ShouldRender);
    }

    private static BrowserOverlayMetricSegment Segment(BrowserOverlayDisplayModel model, string label)
    {
        return Assert.Single(model.Metrics.SelectMany(row => row.Segments), segment => segment.Label == label);
    }

    private static BrowserOverlayDisplayModel BrowserModel(
        BrowserOverlayModelFactory factory,
        string overlayId,
        LiveTelemetrySnapshot snapshot)
    {
        var settings = new ApplicationSettings();
        settings.GetOrAddOverlay(overlayId, 900, 750).Enabled = true;
        Assert.True(factory.TryBuild(overlayId, snapshot, settings, Now, out var response));
        return response.Model;
    }

    private static BrowserOverlayModelFactory CreateBrowserFactory(bool fuelV2)
    {
        var history = new SessionHistoryQueryService(new SessionHistoryOptions
        {
            Enabled = false,
            ResolvedUserHistoryRoot = Path.GetTempPath(),
            ResolvedBaselineHistoryRoot = Path.GetTempPath()
        });
        return new BrowserOverlayModelFactory(history, fuelV2OverlayOptions: new FuelV2OverlayOptions(fuelV2));
    }

    private static HistoricalSessionContext Context(int sessionPlayerCarIdx, bool? isSpectator)
    {
        return new HistoricalSessionContext
        {
            Car = new HistoricalCarIdentity { DriverCarFuelMaxLiters = 90d },
            Track = new HistoricalTrackIdentity(),
            Session = new HistoricalSessionIdentity { SessionType = "Practice" },
            Conditions = new HistoricalSessionInfoConditions(),
            DriverCarIdx = sessionPlayerCarIdx,
            Drivers = [new HistoricalSessionDriver { CarIdx = sessionPlayerCarIdx, IsSpectator = isSpectator }]
        };
    }

    private static LiveTelemetrySnapshot ActiveStop(double fuelLiters)
    {
        var context = Context(PlayerCarIdx, isSpectator: false);
        var sample = new HistoricalTelemetrySample(
            CapturedAtUtc: Now,
            SessionTime: 251d,
            SessionTick: 999,
            SessionInfoUpdate: 1,
            IsOnTrack: false,
            IsInGarage: false,
            OnPitRoad: true,
            PitstopActive: true,
            PlayerCarInPitStall: true,
            FuelLevelLiters: fuelLiters,
            FuelLevelPercent: fuelLiters / 90d,
            FuelUsePerHourKg: 0d,
            SpeedMetersPerSecond: 0d,
            Lap: 3,
            LapCompleted: 2,
            LapDistPct: 0.9d,
            LapLastLapTimeSeconds: 64.1d,
            LapBestLapTimeSeconds: 64.1d,
            AirTempC: 20d,
            TrackTempCrewC: 24d,
            TrackWetness: 1,
            WeatherDeclaredWet: false,
            PlayerTireCompound: 0,
            PlayerCarIdx: PlayerCarIdx,
            RawCamCarIdx: SpectatedCarIdx,
            FocusCarIdx: SpectatedCarIdx,
            FocusLapDistPct: 0.25d,
            PlayerTrackSurface: 1,
            PitServiceFlags: 0x10,
            PitServiceFuelLiters: 90d,
            IsOnTrackCar: true);
        return LiveTelemetrySnapshot.Empty with
        {
            IsConnected = true,
            IsCollecting = true,
            LastUpdatedAtUtc = Now,
            Context = context,
            Combo = HistoricalComboIdentity.From(context),
            LatestSample = sample,
            Fuel = LiveFuelSnapshot.From(context, sample).WithMeasuredFuelPerLap(0.633d),
            FuelPerLapWindow = LiveFuelPerLapWindow.Empty with
            {
                AcceptedSampleCount = 1,
                CleanSamples = [new(0.633d, 1d, 0.633d, 64.1d, 10d, 74.1d)]
            },
            HasFrameForCurrentContext = true,
            HasSessionInfoForCurrentCollection = true
        };
    }
}
