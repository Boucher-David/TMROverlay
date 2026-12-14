using System.Globalization;
using TmrOverlay.App.Overlays.SessionWeather;
using TmrOverlay.App.Overlays.SimpleTelemetry;
using TmrOverlay.App.Overlays.Standings;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.Abstractions;

internal sealed record OverlayTimingChromeItem(string Key, string Value, string Source, int? CarIdx = null);

internal static class OverlayTimingChrome
{
    public static OverlayTimingChromeItem? LapProgress(OverlaySettings settings, LiveTelemetrySnapshot snapshot)
    {
        var sessionKind = OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot);
        if (!snapshot.HasFrameForCurrentContext || !OverlayChromeSettings.ShowHeaderLapProgress(settings, sessionKind))
        {
            return null;
        }

        var models = snapshot.CompleteModels();
        var isRace = sessionKind == OverlaySessionKind.Race;
        var carIdx = isRace ? models.Timing.OverallLeaderCarIdx : models.Reference.FocusCarIdx;
        if (models.Session.SessionState != 4 || carIdx is not { } car
            || TimingRow(models.Timing, car)?.LapCompleted is not int completed || completed is < 0 or >= 32767)
        {
            return null;
        }

        var currentLap = completed + 1;
        var configuredLaps = snapshot.Context.Session.SessionLaps;
        var scheduledLaps = string.IsNullOrWhiteSpace(configuredLaps)
            ? models.Session.SessionLapsTotal
            : int.TryParse(configuredLaps, NumberStyles.Integer, CultureInfo.InvariantCulture, out var laps) ? laps : (int?)null;
        var text = isRace && scheduledLaps is > 0 and < 32767 && scheduledLaps >= currentLap
            ? FormattableString.Invariant($"Lap {currentLap}/{scheduledLaps}")
            : FormattableString.Invariant($"Lap {currentLap}");
        return new OverlayTimingChromeItem("lapProgress", text, isRace ? "overall-leader-completed-laps" : "focus-completed-laps", car);
    }

    public static string HeaderText(OverlaySettings settings, LiveTelemetrySnapshot snapshot, string unitSystem)
    {
        var parts = new List<string>(2);
        if (OverlayChromeSettings.ShowHeaderTimeRemaining(settings, snapshot)
            && OverlayHeaderTimeFormatter.FormatTimeRemaining(snapshot) is { Length: > 0 } remaining)
        {
            parts.Add(remaining);
        }
        if (LapProgress(settings, snapshot) is { } lap)
        {
            parts.Add(lap.Value);
        }
        parts.AddRange(SdkHeaderItems(settings, snapshot, unitSystem).Select(item => item.Value));
        return string.Join(" | ", parts);
    }

    public static string FooterText(IReadOnlyList<OverlayTimingChromeItem> items) =>
        string.Join("  |  ", items.Select(item => item.Value));

    public static IReadOnlyList<OverlayTimingChromeItem> SdkHeaderItems(
        OverlaySettings settings, LiveTelemetrySnapshot snapshot, string unitSystem)
    {
        var session = OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot);
        if (!snapshot.HasFrameForCurrentContext || !OverlayChromeSettings.HasSelectedSdkOptions(settings, session, "header"))
        {
            return [];
        }

        var models = snapshot.CompleteModels();
        var weather = models.Weather;
        var hasSessionInfo = snapshot.HasSessionInfoForCurrentCollection;
        List<OverlayTimingChromeItem> items = [];

        Add(OverlayChromeSettings.SessionType, hasSessionInfo ? models.Session.SessionType : null, "SessionInfo.SessionType");
        if (session == OverlaySessionKind.Race)
        {
            Add(OverlayChromeSettings.RaceLength, RaceLength(snapshot, models.Session), "SessionLaps/SessionTime");
            if (ScheduledLapCount(snapshot, models.Session) is not null && models.Session.SessionLapsRemain is >= 0 and < 32767 and var laps)
            {
                Add(OverlayChromeSettings.LapsRemaining, FormattableString.Invariant($"{laps} laps left"), "SessionLapsRemainEx");
            }
            else if (models.Session.SessionState is >= 4
                && LiveRaceLapBudgetEstimator.IsTimedRace(snapshot.Context, models.Session)
                && LiveRaceProgressProjector.EstimatedLeaderLapsRemaining(models.RaceProgress, models.RaceProjection) is { } estimate)
            {
                Add(OverlayChromeSettings.LapsRemaining, FormattableString.Invariant($"{estimate:0} est laps left"),
                    "projected-overall-leader-finish");
            }
        }
        Add(OverlayChromeSettings.TrackName, hasSessionInfo ? models.Session.TrackDisplayName : null, "WeekendInfo.TrackDisplayName");
        Add(OverlayChromeSettings.Weather, weather.TrackWetness is >= 1 and <= 7 ? weather.TrackWetnessLabel : weather.SkiesLabel, "TrackWetness/Skies");
        Add(OverlayChromeSettings.TrackTemperature, TemperatureLabel("Track", weather.TrackTempCrewC, unitSystem), "TrackTempCrew");
        Add(OverlayChromeSettings.AirTemperature, TemperatureLabel("Air", weather.AirTempC, unitSystem), "AirTemp");
        if (weather.PrecipitationPercent is >= 0d and <= 100d and var rain)
        {
            Add(OverlayChromeSettings.Rain, FormattableString.Invariant($"Rain {rain:0.#}%"), "Precipitation");
        }
        Add(OverlayChromeSettings.Wind, Wind(weather, unitSystem), "WindVel/WindDir");
        Add(OverlayChromeSettings.TrackUsage, hasSessionInfo ? weather.RubberState : null, "SessionTrackRubberState");

        if (snapshot.LatestSample?.SessionTimeOfDaySeconds is >= 0 and < 86400 and var simSeconds)
        {
            var simTime = TimeOnly.FromTimeSpan(TimeSpan.FromSeconds(Math.Floor(simSeconds)));
            Add(OverlayChromeSettings.SimClock, $"Sim {simTime.ToString("t", CultureInfo.CurrentCulture)}", "SessionTimeOfDay");
        }
        if (snapshot.LastUpdatedAtUtc is { } updatedAt)
        {
            Add(OverlayChromeSettings.LocalClock, $"Local {updatedAt.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}", "host-local-clock");
        }
        if (SelectedFuelItem(settings, snapshot, models.PitService.Request, session,
            OverlayChromeSettings.HeaderFuelSelected, unitSystem) is { } fuel)
        {
            items.Add(fuel);
        }

        return items;

        void Add(OverlayChromeSettings.SdkOption option, string? value, string source)
        {
            if (!string.IsNullOrWhiteSpace(value) && OverlayChromeSettings.ShowSdkOption(settings, session, option))
            {
                items.Add(new OverlayTimingChromeItem(option.Id, value, source));
            }
        }
    }

    public static IReadOnlyList<OverlayTimingChromeItem> FooterItems(
        OverlaySettings settings, LiveTelemetrySnapshot snapshot, string unitSystem = "Metric")
    {
        var session = OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot);
        var combined = OverlayChromeSettings.ShowFooterFocusLapTimes(settings, session);
        if (!snapshot.HasFrameForCurrentContext || (!combined && !OverlayChromeSettings.HasSelectedSdkOptions(settings, session, "footer")))
        {
            return [];
        }

        List<OverlayTimingChromeItem> items = [];
        var models = snapshot.CompleteModels();
        var focus = models.Reference.FocusCarIdx;
        if (focus is { } car)
        {
            var timing = TimingRow(models.Timing, car);
            if (combined || Enabled(OverlayChromeSettings.LastLap))
            {
                AddLapTime("focusLastLap", "Last", timing?.LastLapTimeSeconds, "focus-live-timing", car);
            }
            if (combined || Enabled(OverlayChromeSettings.BestLap))
            {
                AddLapTime("focusBestLap", "Best", timing?.BestLapTimeSeconds, "focus-live-timing", car);
            }
            if (Enabled(OverlayChromeSettings.RecentLaps) && snapshot.RecentFocusLapTimes.Count > 0)
            {
                var laps = snapshot.RecentFocusLapTimes.Select(lap => StandingsOverlayViewModel.FormatLapTime(lap.Seconds));
                items.Add(new("focusRecentLaps", $"Recent {string.Join(" / ", laps)}", "CarIdxLastLapTime/CarIdxLapCompleted", car));
            }

            var sample = snapshot.LatestSample;
            var isLocalFocus = sample?.PlayerCarIdx == car && models.Reference.PlayerCarIdx == car;
            if (Enabled(OverlayChromeSettings.SessionBestDelta) && isLocalFocus
                && sample?.LapDeltaToSessionBestLapOk == true
                && sample.LapDeltaToSessionBestLapSeconds is > -86400d and < 86400d and var delta)
            {
                items.Add(new("sessionBestDelta",
                    FormattableString.Invariant($"Δ best {delta:+0.000;-0.000;0.000}s"), "LapDeltaToSessionBestLap", car));
            }
            if (Enabled(OverlayChromeSettings.Incidents))
            {
                var liveIncidents = isLocalFocus ? sample?.PlayerCarTeamIncidentCount : null;
                var scoredIncidents = snapshot.HasSessionInfoForCurrentCollection
                    ? snapshot.Context.ResultPositions.FirstOrDefault(row => row.CarIdx == car)?.Incidents : null;
                if (liveIncidents is >= 0 || scoredIncidents is >= 0)
                {
                    var fromLive = liveIncidents is >= 0;
                    var incidents = fromLive ? liveIncidents : scoredIncidents;
                    items.Add(new("focusIncidents", FormattableString.Invariant($"Inc {incidents}x"),
                        fromLive ? "PlayerCarTeamIncidentCount" : "ResultsPositions.Incidents", car));
                }
            }
        }
        if (Enabled(OverlayChromeSettings.SessionFastest) && snapshot.HasSessionInfoForCurrentCollection
            && snapshot.Context.SessionFastestLap is { } fastest)
        {
            AddLapTime("sessionFastestLap", "Fastest", fastest.FastestTimeSeconds, "ResultsFastestLap.FastestTime", fastest.CarIdx);
        }
        if (SelectedFuelItem(settings, snapshot, models.PitService.Request, session,
            OverlayChromeSettings.FooterFuelSelected, unitSystem) is { } fuel)
        {
            items.Add(fuel);
        }

        return items;

        bool Enabled(OverlayChromeSettings.SdkOption option) => OverlayChromeSettings.ShowSdkOption(settings, session, option);

        void AddLapTime(string key, string label, double? seconds, string source, int? carIdx)
        {
            var time = StandingsOverlayViewModel.FormatLapTime(seconds);
            if (time != "--")
            {
                items.Add(new(key, $"{label} {time}", source, carIdx));
            }
        }
    }

    private static OverlayTimingChromeItem? SelectedFuelItem(
        OverlaySettings settings, LiveTelemetrySnapshot snapshot, LivePitServiceRequest request, OverlaySessionKind? session,
        OverlayChromeSettings.SdkOption option, string unitSystem)
    {
        if (!OverlayChromeSettings.ShowSdkOption(settings, session, option)
            || snapshot.LatestSample is not { PlayerCarIdx: >= 0 and var car } sample
            || (!sample.IsOnTrack && !sample.IsInGarage && !sample.PlayerCarInPitStall)
            || request.SelectedFuelLiters is not { } liters)
        {
            return null;
        }

        var amount = SimpleTelemetryOverlayViewModel.FormatFuelVolume(liters, unitSystem);
        return new OverlayTimingChromeItem(option.Id, $"Fuel selected {amount}", "PitSvFuel/PitSvFlags", car);
    }

    private static string? TemperatureLabel(string label, double? celsius, string unitSystem)
    {
        var formatted = SimpleTelemetryOverlayViewModel.FormatTemperature(celsius, unitSystem);
        return formatted == "--" ? null : $"{label} {formatted}";
    }

    private static string? Wind(LiveWeatherModel weather, string unitSystem)
    {
        var speed = weather.WindVelocityMetersPerSecond is >= 0
            ? SimpleTelemetryOverlayViewModel.FormatSpeed(weather.WindVelocityMetersPerSecond, unitSystem) : "--";
        var direction = SessionWeatherOverlayViewModel.FormatCardinalDirection(weather.WindDirectionRadians);
        return speed == "--" && direction is null ? null
            : $"Wind {string.Join(" ", new[] { direction, speed == "--" ? null : speed }.Where(value => value is not null))}";
    }

    private static int? ScheduledLapCount(LiveTelemetrySnapshot snapshot, LiveSessionModel session)
    {
        var configuredLaps = snapshot.HasSessionInfoForCurrentCollection ? snapshot.Context.Session.SessionLaps : null;
        var laps = string.IsNullOrWhiteSpace(configuredLaps)
            ? session.SessionLapsTotal
            : int.TryParse(configuredLaps, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : (int?)null;
        return laps is > 0 and < 32767 ? laps : null;
    }

    private static string? RaceLength(LiveTelemetrySnapshot snapshot, LiveSessionModel session)
    {
        var laps = ScheduledLapCount(snapshot, session);
        var seconds = session.SessionTimeTotalSeconds;
        if (snapshot.HasSessionInfoForCurrentCollection
            && snapshot.Context.Session.SessionTime is { } configuredTime)
        {
            var value = configuredTime.Replace("sec", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
            seconds = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        }
        var duration = seconds is > 0 and < 604800 ? SimpleTelemetryOverlayViewModel.FormatDuration(seconds, compact: true) : null;
        return (laps, duration) switch
        {
            ({ } count, { } length) => FormattableString.Invariant($"{count} laps / {length}"),
            ({ } count, null) => FormattableString.Invariant($"{count} laps"),
            (null, _) => duration
        };
    }

    private static LiveTimingRow? TimingRow(LiveTimingModel timing, int carIdx) =>
        timing.OverallRows.FirstOrDefault(row => row.CarIdx == carIdx)
        ?? timing.ClassRows.FirstOrDefault(row => row.CarIdx == carIdx)
        ?? (timing.FocusRow?.CarIdx == carIdx ? timing.FocusRow : null);
}
