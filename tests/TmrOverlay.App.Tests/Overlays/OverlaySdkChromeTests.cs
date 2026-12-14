using System.Globalization;
using TmrOverlay.App.History;
using TmrOverlay.App.Overlays.Abstractions;
using TmrOverlay.App.Overlays.BrowserSources;
using TmrOverlay.App.Overlays.SettingsPanel;
using TmrOverlay.App.Telemetry;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class OverlaySdkChromeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 18, 24, 0, TimeSpan.Zero);

    [Fact]
    public void SelectedHeaderOptionsRenderOnlyTheirOwnSdkFact()
    {
        var snapshot = Snapshot();
        IReadOnlyDictionary<OverlayChromeSettings.SdkOption, string> expected =
            new Dictionary<OverlayChromeSettings.SdkOption, string>
            {
                [OverlayChromeSettings.SessionType] = "Race",
                [OverlayChromeSettings.RaceLength] = "120 laps / 4:00:00",
                [OverlayChromeSettings.LapsRemaining] = "57 laps left",
                [OverlayChromeSettings.TrackName] = "Lime Rock Park",
                [OverlayChromeSettings.Weather] = "lightly wet",
                [OverlayChromeSettings.TrackTemperature] = "Track 31 C",
                [OverlayChromeSettings.AirTemperature] = "Air 22 C",
                [OverlayChromeSettings.Rain] = "Rain 17.5%",
                [OverlayChromeSettings.Wind] = "Wind E 18 km/h",
                [OverlayChromeSettings.TrackUsage] = "Moderately low",
                [OverlayChromeSettings.SimClock] = $"Sim {new TimeOnly(14, 24).ToString("t", CultureInfo.CurrentCulture)}",
                [OverlayChromeSettings.LocalClock] = $"Local {Now.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}",
                [OverlayChromeSettings.HeaderFuelSelected] = "Fuel selected 104.9 L"
            };
        Assert.Equal(OverlayChromeSettings.SdkOptions.Count(option => option.Area == "header"), expected.Count);

        foreach (var (option, value) in expected)
        {
            var settings = new OverlaySettings { Id = "standings" };
            Assert.Empty(OverlayTimingChrome.SdkHeaderItems(settings, snapshot, "Metric"));
            settings.SetBooleanOption(option.Key("practice"), true);
            Assert.Empty(OverlayTimingChrome.SdkHeaderItems(settings, snapshot, "Metric"));
            settings.SetBooleanOption(option.Key("race"), true);
            var rendered = Assert.Single(OverlayTimingChrome.SdkHeaderItems(settings, snapshot, "Metric"));
            Assert.Equal(option.Id, rendered.Key);
            Assert.Equal(value, rendered.Value);
            Assert.NotEmpty(rendered.Source);
        }
    }

    [Fact]
    public void SelectedFooterOptionsKeepFocusAndSdkScopes()
    {
        var snapshot = Snapshot();
        var expected = new Dictionary<OverlayChromeSettings.SdkOption, (string Value, string Source)>
        {
            [OverlayChromeSettings.LastLap] = ("Last 8:45.800", "focus-live-timing"),
            [OverlayChromeSettings.BestLap] = ("Best 8:41.600", "focus-live-timing"),
            [OverlayChromeSettings.RecentLaps] = ("Recent 8:45.800 / 8:43.300 / 8:41.600", "CarIdxLastLapTime/CarIdxLapCompleted"),
            [OverlayChromeSettings.SessionFastest] = ("Fastest 47.192", "ResultsFastestLap.FastestTime"),
            [OverlayChromeSettings.SessionBestDelta] = ("Δ best +0.382s", "LapDeltaToSessionBestLap"),
            [OverlayChromeSettings.Incidents] = ("Inc 3x", "PlayerCarTeamIncidentCount"),
            [OverlayChromeSettings.FooterFuelSelected] = ("Fuel selected 104.9 L", "PitSvFuel/PitSvFlags")
        };
        Assert.Equal(OverlayChromeSettings.SdkOptions.Count(option => option.Area == "footer"), expected.Count);

        foreach (var (option, result) in expected)
        {
            var settings = new OverlaySettings { Id = "relative" };
            Assert.Empty(OverlayTimingChrome.FooterItems(settings, snapshot));
            settings.SetBooleanOption(option.Key("race"), true);
            var item = Assert.Single(OverlayTimingChrome.FooterItems(settings, snapshot));
            Assert.Equal(result.Value, item.Value);
            Assert.Equal(result.Source, item.Source);
            Assert.Equal(option == OverlayChromeSettings.SessionFastest ? 13 : 42, item.CarIdx);
        }

        var remoteSettings = Selected("relative", OverlayChromeSettings.SessionBestDelta, OverlayChromeSettings.Incidents);
        var remote = snapshot with
        {
            Models = snapshot.Models with { Reference = snapshot.Models.Reference with { FocusCarIdx = 13 } }
        };
        var remoteItem = Assert.Single(OverlayTimingChrome.FooterItems(remoteSettings, remote));
        Assert.Equal("Inc 7x", remoteItem.Value);
        Assert.Equal("ResultsPositions.Incidents", remoteItem.Source);
        Assert.Equal(13, remoteItem.CarIdx);

        var invalidDelta = snapshot with { LatestSample = snapshot.LatestSample! with { LapDeltaToSessionBestLapOk = false } };
        var localItem = Assert.Single(OverlayTimingChrome.FooterItems(remoteSettings, invalidDelta));
        Assert.Equal("Inc 3x", localItem.Value);
    }

    [Fact]
    public void SelectedFuelUsesTheLocalRequestAndClearsWhenTheFlagIsOff()
    {
        var snapshot = Snapshot();
        var settings = Selected("fuel-calculator", OverlayChromeSettings.HeaderFuelSelected, OverlayChromeSettings.FooterFuelSelected);
        Assert.Equal("Fuel selected 27.7 gal", Assert.Single(OverlayTimingChrome.FooterItems(settings, snapshot, "Imperial")).Value);
        Assert.Equal(42, Assert.Single(OverlayTimingChrome.SdkHeaderItems(settings, snapshot, "Metric")).CarIdx);

        var deselected = snapshot with
        {
            LatestSample = snapshot.LatestSample! with { PitServiceFlags = 0 },
            Models = snapshot.Models with
            {
                PitService = snapshot.Models.PitService with { Request = snapshot.Models.PitService.Request with { Fuel = false } }
            }
        };
        Assert.Empty(OverlayTimingChrome.SdkHeaderItems(settings, deselected, "Metric"));
        Assert.Empty(OverlayTimingChrome.FooterItems(settings, deselected));

        var spectating = snapshot with
        {
            LatestSample = snapshot.LatestSample! with { IsOnTrack = false, IsInGarage = false, PlayerCarInPitStall = false }
        };
        Assert.Empty(OverlayTimingChrome.SdkHeaderItems(settings, spectating, "Metric"));
        Assert.Empty(OverlayTimingChrome.FooterItems(settings, spectating));
    }

    [Fact]
    public void FalseFreshnessAndTimedSessionsSuppressUnsupportedValues()
    {
        var snapshot = Snapshot();
        var settings = Selected("standings", OverlayChromeSettings.RaceLength, OverlayChromeSettings.LapsRemaining,
            OverlayChromeSettings.Weather, OverlayChromeSettings.SessionFastest);
        var timed = snapshot with { Context = ParseSession("unlimited", "14400 sec") };
        Assert.DoesNotContain(OverlayTimingChrome.SdkHeaderItems(settings, timed, "Metric"), item => item.Key == "laps-remaining");
        Assert.Contains(OverlayTimingChrome.SdkHeaderItems(settings, timed, "Metric"), item => item.Value == "4:00:00");

        var pending = snapshot with { HasFrameForCurrentContext = false };
        Assert.Empty(OverlayTimingChrome.SdkHeaderItems(settings, pending, "Metric"));
        Assert.Empty(OverlayTimingChrome.FooterItems(settings, pending));
        Assert.Empty(OverlayTimingChrome.FooterItems(settings, snapshot with { HasSessionInfoForCurrentCollection = false }));

        var invalidClock = snapshot with { LatestSample = snapshot.LatestSample! with { SessionTimeOfDaySeconds = 86400 } };
        Assert.Empty(OverlayTimingChrome.SdkHeaderItems(Selected("standings", OverlayChromeSettings.SimClock), invalidClock, "Metric"));
    }

    [Fact]
    public void TimedRaceHeaderShowsClockAndSelectedLeaderLapEstimate()
    {
        var snapshot = Snapshot();
        snapshot = snapshot with
        {
            Context = ParseSession("unlimited", "600 sec"),
            Models = snapshot.Models with
            {
                Session = snapshot.Models.Session with
                {
                    SessionState = 4,
                    SessionTimeRemainSeconds = 509.65d,
                    SessionTimeTotalSeconds = 600d,
                    SessionLapsRemain = 32767,
                    SessionLapsTotal = 32767,
                    RaceLaps = 2
                },
                RaceProgress = LiveRaceProgressModel.Empty with { OverallLeaderProgressLaps = 1.43d },
                RaceProjection = LiveRaceProjectionModel.Empty with { EstimatedFinishLap = 10d }
            }
        };
        var settings = Selected("standings", OverlayChromeSettings.LapsRemaining);

        var item = Assert.Single(OverlayTimingChrome.SdkHeaderItems(settings, snapshot, "Metric"));
        Assert.Equal("9 est laps left", item.Value);
        Assert.Equal("projected-overall-leader-finish", item.Source);
        Assert.Contains("00:08:30", OverlayTimingChrome.HeaderText(settings, snapshot, "Metric"));
    }

    [Theory]
    [InlineData("standings")]
    [InlineData("relative")]
    [InlineData("fuel-calculator")]
    [InlineData("gap-to-leader")]
    [InlineData("session-weather")]
    [InlineData("pit-service")]
    public void EveryEligibleSettingsMatrixOffersTheSameSdkChoices(string id)
    {
        foreach (var option in OverlayChromeSettings.SdkOptions)
        {
            var rows = option.Area == "header" ? SettingsOverlayTabSections.HeaderChromeRowsFor(id)
                : SettingsOverlayTabSections.FooterChromeRowsFor(id);
            var row = Assert.Single(rows.Where(row => row.RaceKey == option.Key("race")));
            Assert.Equal(option.Label, row.Label);
            Assert.False(row.DefaultEnabled);
        }
    }

    [Theory]
    [InlineData("car-radar")]
    [InlineData("flags")]
    [InlineData("stream-chat")]
    public void ExcludedOverlaysIgnoreImportedChromeSettings(string id)
    {
        var settings = Selected(id, OverlayChromeSettings.Weather, OverlayChromeSettings.LastLap);
        Assert.Empty(SettingsOverlayTabSections.HeaderChromeRowsFor(id));
        Assert.Empty(SettingsOverlayTabSections.FooterChromeRowsFor(id));
        Assert.Empty(OverlayTimingChrome.SdkHeaderItems(settings, Snapshot(), "Metric"));
        Assert.Empty(OverlayTimingChrome.FooterItems(settings, Snapshot()));
    }

    [Fact]
    public void LocalhostPublishesTheSameSdkItemsWithSourceAndSettingEvidence()
    {
        var settings = new ApplicationSettings();
        var overlay = Selected("standings", OverlayChromeSettings.TrackTemperature, OverlayChromeSettings.SessionFastest);
        overlay.Enabled = true;
        settings.Overlays.Add(overlay);
        var factory = new BrowserOverlayModelFactory(new SessionHistoryQueryService(new SessionHistoryOptions
        {
            Enabled = false,
            ResolvedUserHistoryRoot = Path.GetTempPath(),
            ResolvedBaselineHistoryRoot = Path.GetTempPath()
        }));

        Assert.True(factory.TryBuild("standings", Snapshot(), settings, Now, out var response));
        Assert.True(response.Model.ShouldRender);
        Assert.Contains(response.Model.HeaderItems, item => item.Value == "Track 31 C" && item.Source == "TrackTempCrew");
        Assert.Equal("ResultsFastestLap.FastestTime", Assert.Single(response.Model.FooterItems!).Source);
        Assert.Contains(response.Model.EffectiveSettings!.Settings, item =>
            item.Key == OverlayChromeSettings.TrackTemperature.Key("race") && Equals(item.Value, true));
    }

    [Fact]
    public void RecentLapHistoryWaitsForNewTimingCapsHistoryAndResetsOnRewind()
    {
        var sample = Snapshot().LatestSample!;
        var history = new LiveSdkLapHistory();
        Assert.Empty(history.Observe(sample, 42));
        var crossing = sample with { SessionTime = sample.SessionTime + 1, TeamLapCompleted = 119 };
        Assert.Empty(history.Observe(crossing, 42));
        var updated = crossing with { TeamLastLapTimeSeconds = 530d };
        Assert.Equal(new LiveSdkLapTime(119, 530d), Assert.Single(history.Observe(updated, 42)));
        for (var lap = 120; lap <= 123; lap++)
        {
            updated = updated with { SessionTime = updated.SessionTime + 1, TeamLapCompleted = lap, TeamLastLapTimeSeconds = 420d + lap };
            history.Observe(updated, 42);
        }

        Assert.Equal([123, 122, 121], history.Observe(updated, 42).Select(lap => lap.LapNumber));
        Assert.Empty(history.Observe(sample, 42));
    }

    private static OverlaySettings Selected(string id, params OverlayChromeSettings.SdkOption[] options)
    {
        var settings = new OverlaySettings { Id = id };
        foreach (var option in options)
        {
            settings.SetBooleanOption(option.Key("race"), true);
        }
        return settings;
    }

    private static LiveTelemetrySnapshot Snapshot()
    {
        var preview = SessionPreviewTelemetryFixtures.Build(OverlaySessionKind.Race, Now, 1);
        return preview with
        {
            Context = ParseSession("120", "14400 sec"),
            Models = preview.Models with
            {
                Session = preview.Models.Session with { TrackDisplayName = "Lime Rock Park", SessionLapsRemain = 57, SessionLapsTotal = 120 },
                Weather = preview.Models.Weather with
                {
                    TrackWetness = 4, TrackWetnessLabel = "lightly wet", PrecipitationPercent = 17.5,
                    WindVelocityMetersPerSecond = 5, WindDirectionRadians = Math.PI / 2, RubberState = "Moderately low"
                }
            }
        };
    }

    private static HistoricalSessionContext ParseSession(string laps, string time) =>
        SessionInfoSummaryParser.Parse($"""
            SessionInfo:
             CurrentSessionNum: 2
             Sessions:
             - SessionNum: 1
               SessionType: Lone Qualify
               ResultsFastestLap:
               - CarIdx: 81
                 FastestTime: 44.12
             - SessionNum: 2
               SessionType: Race
               SessionLaps: {laps}
               SessionTime: {time}
               ResultsPositions:
               - Position: 1
                 CarIdx: 13
                 Incidents: 7
               ResultsFastestLap:
               - CarIdx: 13
                 FastestLap: 4
                 FastestTime: 47.192
            """);
}
