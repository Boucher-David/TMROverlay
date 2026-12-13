using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.Core.Overlays;

internal static class OverlayChromeSettings
{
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
        settings.Id == "relative" && IsEnabledForSession(settings, sessionKind,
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
        return IsEnabledForSession(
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
                .Concat(OptInChromeOptionKeys.Select(key => $"{key}:{settings.GetBooleanOption(key, defaultValue: false)}")));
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
