using TmrOverlay.App.Overlays.Standings;
using System.Globalization;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.Abstractions;

internal sealed record OverlayTimingChromeItem(string Key, string Value, string Source, int CarIdx);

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

    public static IReadOnlyList<OverlayTimingChromeItem> FocusLapTimes(OverlaySettings settings, LiveTelemetrySnapshot snapshot)
    {
        var sessionKind = OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot);
        if (!snapshot.HasFrameForCurrentContext || !OverlayChromeSettings.ShowFooterFocusLapTimes(settings, sessionKind))
        {
            return [];
        }

        var models = snapshot.CompleteModels();
        if (models.Reference.FocusCarIdx is not { } focus)
        {
            return [];
        }

        var timing = TimingRow(models.Timing, focus);
        List<OverlayTimingChromeItem> items = [];
        AddLapTime("focusLastLap", "Last", timing?.LastLapTimeSeconds);
        AddLapTime("focusBestLap", "Best", timing?.BestLapTimeSeconds);
        return items;

        void AddLapTime(string key, string label, double? timingSeconds)
        {
            var time = StandingsOverlayViewModel.FormatLapTime(timingSeconds);
            if (time != "--")
            {
                items.Add(new OverlayTimingChromeItem(key, $"{label} {time}", "focus-live-timing", focus));
            }
        }
    }

    private static LiveTimingRow? TimingRow(LiveTimingModel timing, int carIdx) =>
        timing.OverallRows.FirstOrDefault(row => row.CarIdx == carIdx)
        ?? timing.ClassRows.FirstOrDefault(row => row.CarIdx == carIdx)
        ?? (timing.FocusRow?.CarIdx == carIdx ? timing.FocusRow : null);
}
