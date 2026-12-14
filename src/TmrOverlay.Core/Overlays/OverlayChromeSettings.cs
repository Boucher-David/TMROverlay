using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.Core.Overlays;

internal static class OverlayChromeSettings
{
    internal sealed record SdkOption(string Area, string Id, string Label)
    {
        public string Key(string session) => $"chrome.{Area}.{Id}.{session}";
    }

    public static readonly SdkOption SessionType = new("header", "session-type", "Session type");
    public static readonly SdkOption LapsRemaining = new("header", "laps-remaining", "Laps remaining");
    public static readonly SdkOption Wind = new("header", "wind", "Wind");
    public static readonly SdkOption TrackUsage = new("header", "track-usage", "Track usage");
    public static readonly SdkOption SimClock = new("header", "sim-clock", "Sim clock");
    public static readonly SdkOption LocalClock = new("header", "local-clock", "Local clock");
    public static readonly SdkOption RaceLength = new("header", "race-length", "Race length");
    public static readonly SdkOption Weather = new("header", "weather", "Weather");
    public static readonly SdkOption TrackName = new("header", "track-name", "Track name");
    public static readonly SdkOption TrackTemperature = new("header", "track-temperature", "Track temperature");
    public static readonly SdkOption AirTemperature = new("header", "air-temperature", "Air temperature");
    public static readonly SdkOption Rain = new("header", "rain", "Rain");
    public static readonly SdkOption HeaderFuelSelected = new("header", "fuel-selected", "Fuel selected");
    public static readonly SdkOption LastLap = new("footer", "last-lap", "Last lap");
    public static readonly SdkOption BestLap = new("footer", "best-lap", "Best lap");
    public static readonly SdkOption RecentLaps = new("footer", "last-3-laps", "Last 3 laps");
    public static readonly SdkOption SessionFastest = new("footer", "session-fastest", "Session fastest");
    public static readonly SdkOption SessionBestDelta = new("footer", "session-best-delta", "Live delta to session best");
    public static readonly SdkOption Incidents = new("footer", "incidents", "Incidents");
    public static readonly SdkOption FooterFuelSelected = new("footer", "fuel-selected", "Fuel selected");

    public static IReadOnlyList<SdkOption> SdkOptions { get; } =
        [SessionType, RaceLength, LapsRemaining, TrackName, Weather, TrackTemperature, AirTemperature, Rain, Wind, TrackUsage,
            SimClock, LocalClock, HeaderFuelSelected, LastLap, BestLap, RecentLaps, SessionFastest, SessionBestDelta,
            Incidents, FooterFuelSelected];

    private static readonly string[] SessionKeys = ["test", "practice", "qualifying", "race"];

    public static bool SupportsSdkChrome(string id) =>
        id is "standings" or "relative" or "fuel-calculator" or "gap-to-leader" or "session-weather" or "pit-service";

    public static bool ShowSdkOption(OverlaySettings settings, OverlaySessionKind? session, SdkOption option) =>
        SupportsSdkChrome(settings.Id) && IsEnabledForSession(settings, session,
            option.Key("test"), option.Key("practice"), option.Key("qualifying"), option.Key("race"), defaultValue: false);

    public static bool HasSelectedSdkOptions(OverlaySettings settings, OverlaySessionKind? session, string area) =>
        SdkOptions.Any(option => option.Area == area && ShowSdkOption(settings, session, option));

    private static readonly string[] ChromeOptionKeys =
    [
        OverlayOptionKeys.ChromeHeaderTimeRemainingTest,
        OverlayOptionKeys.ChromeHeaderTimeRemainingPractice,
        OverlayOptionKeys.ChromeHeaderTimeRemainingQualifying,
        OverlayOptionKeys.ChromeHeaderTimeRemainingRace
    ];

    private static readonly string[] OptInChromeOptionKeys =
    [
        OverlayOptionKeys.ChromeHeaderLapProgressTest,
        OverlayOptionKeys.ChromeHeaderLapProgressPractice,
        OverlayOptionKeys.ChromeHeaderLapProgressQualifying,
        OverlayOptionKeys.ChromeHeaderLapProgressRace,
        OverlayOptionKeys.ChromeFooterFocusLapTimesTest,
        OverlayOptionKeys.ChromeFooterFocusLapTimesPractice,
        OverlayOptionKeys.ChromeFooterFocusLapTimesQualifying,
        OverlayOptionKeys.ChromeFooterFocusLapTimesRace
    ];

    public static bool ShowHeaderLapProgress(OverlaySettings settings, OverlaySessionKind? sessionKind) =>
        settings.Id == "standings" && IsEnabledForSession(settings, sessionKind,
            OverlayOptionKeys.ChromeHeaderLapProgressTest, OverlayOptionKeys.ChromeHeaderLapProgressPractice,
            OverlayOptionKeys.ChromeHeaderLapProgressQualifying, OverlayOptionKeys.ChromeHeaderLapProgressRace, defaultValue: false);

    public static bool ShowFooterFocusLapTimes(OverlaySettings settings, OverlaySessionKind? sessionKind) =>
        (settings.Id is "relative" or "standings") && IsEnabledForSession(settings, sessionKind,
            OverlayOptionKeys.ChromeFooterFocusLapTimesTest, OverlayOptionKeys.ChromeFooterFocusLapTimesPractice,
            OverlayOptionKeys.ChromeFooterFocusLapTimesQualifying, OverlayOptionKeys.ChromeFooterFocusLapTimesRace, defaultValue: false);

    public static bool ShowHeaderStatus(OverlaySettings settings, LiveTelemetrySnapshot snapshot)
    {
        return false;
    }

    public static bool ShowHeaderTimeRemaining(OverlaySettings settings, LiveTelemetrySnapshot snapshot)
    {
        return ShowHeaderTimeRemainingForSession(
            settings,
            OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot));
    }

    public static bool ShowHeaderTimeRemainingForSession(OverlaySettings settings, OverlaySessionKind? sessionKind)
    {
        return SupportsSdkChrome(settings.Id) && IsEnabledForSession(
            settings,
            sessionKind,
            OverlayOptionKeys.ChromeHeaderTimeRemainingTest,
            OverlayOptionKeys.ChromeHeaderTimeRemainingPractice,
            OverlayOptionKeys.ChromeHeaderTimeRemainingQualifying,
            OverlayOptionKeys.ChromeHeaderTimeRemainingRace);
    }

    public static bool ShowFooterSource(OverlaySettings settings, LiveTelemetrySnapshot snapshot)
    {
        return ShowFooterSourceForSession(
            settings,
            OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot));
    }

    public static bool ShowFooterSourceForSession(OverlaySettings settings, OverlaySessionKind? sessionKind)
    {
        if (!SupportsFooterSource(settings))
        {
            return false;
        }

        return IsEnabledForSession(
            settings,
            sessionKind,
            OverlayOptionKeys.ChromeFooterSourceTest,
            OverlayOptionKeys.ChromeFooterSourcePractice,
            OverlayOptionKeys.ChromeFooterSourceQualifying,
            OverlayOptionKeys.ChromeFooterSourceRace);
    }

    public static bool SupportsFooterSource(OverlaySettings settings)
    {
        return false;
    }

    public static string SettingsSignature(OverlaySettings settings)
    {
        return string.Join(
            "|",
            ChromeOptionKeys.Select(key => $"{key}:{settings.GetBooleanOption(key, defaultValue: true)}")
                .Concat(OptInChromeOptionKeys.Select(key => $"{key}:{settings.GetBooleanOption(key, defaultValue: false)}"))
                .Concat(SdkOptions.SelectMany(option => SessionKeys.Select(option.Key))
                    .Select(key => $"{key}:{settings.GetBooleanOption(key, defaultValue: false)}")));
    }

    private static bool IsEnabledForSession(
        OverlaySettings settings,
        OverlaySessionKind? sessionKind,
        string testKey,
        string practiceKey,
        string qualifyingKey,
        string raceKey,
        bool defaultValue = true)
    {
        return OverlayAvailabilityEvaluator.NormalizeSessionKind(sessionKind) switch
        {
            OverlaySessionKind.Practice => settings.GetBooleanOption(practiceKey, defaultValue),
            OverlaySessionKind.Qualifying => settings.GetBooleanOption(qualifyingKey, defaultValue),
            OverlaySessionKind.Race => settings.GetBooleanOption(raceKey, defaultValue),
            _ => settings.GetBooleanOption(testKey, defaultValue)
                || settings.GetBooleanOption(practiceKey, defaultValue)
                || settings.GetBooleanOption(qualifyingKey, defaultValue)
                || settings.GetBooleanOption(raceKey, defaultValue)
        };
    }
}
