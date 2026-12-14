using TmrOverlay.Core.PitService;

namespace TmrOverlay.Core.TrackMaps;

internal sealed record TrackMapPitRejoinProjection(
    double Progress,
    double? RangeStartProgress,
    double? RangeEndProgress,
    double SelectedFuelLiters,
    double EstimatedFuelAddedLiters,
    double TimeToExitSeconds,
    string Source)
{
    public double? ReferenceLapSeconds { get; init; }
}

internal sealed record PitRejoinStopTiming(
    double PitEntryProgress,
    double PitExitProgress,
    double PitLaneSeconds,
    double EntryToBoxFuelUsedLiters,
    double BoxToExitFuelUsedLiters,
    double StationaryOverheadSeconds,
    double SecondsPerLiter,
    DateTimeOffset ObservedAtUtc)
{
    public static PitRejoinStopTiming? From(PitServiceRouteObservation route,
        PitServiceStationaryServiceObservation service)
    {
        if (route.QualificationFlags is null || !route.HasCompleteRoute
            || route.PitEntry is not { OnPitRoad: true, LapDistPct: { } entryProgress }
            || route.BoxEntry is not { PlayerCarInPitStall: true } boxEntry
            || route.BoxExit is not { PlayerCarInPitStall: false } boxExit
            || route.PitExit is not { OnPitRoad: false, LapDistPct: { } exitProgress } pitExit
            || !TrackMapPitRejoinCalculator.IsProgress(entryProgress)
            || !TrackMapPitRejoinCalculator.IsProgress(exitProgress)
            || boxEntry.CapturedAtUtc <= route.PitEntry.CapturedAtUtc
            || boxExit.CapturedAtUtc <= boxEntry.CapturedAtUtc
            || pitExit.CapturedAtUtc <= boxExit.CapturedAtUtc
            || !HasCompatibleStopClocks(route.PitEntry, pitExit)
            || route.EntryToBoxSeconds is not { } entrySeconds || !double.IsFinite(entrySeconds)
            || route.BoxToExitSeconds is not { } exitSeconds || !double.IsFinite(exitSeconds)
            || route.EntryToBoxFuelUsedLiters is not { } entryFuel || !double.IsFinite(entryFuel)
            || route.BoxToExitFuelUsedLiters is not { } exitFuel || !double.IsFinite(exitFuel)
            || !TryFuelOnlyFlow(service, boxEntry.CapturedAtUtc, boxExit.CapturedAtUtc,
                out var flowDuration, out var addedLiters))
        {
            return null;
        }

        var boxSeconds = (boxExit.CapturedAtUtc - boxEntry.CapturedAtUtc).TotalSeconds;
        return new PitRejoinStopTiming(entryProgress, exitProgress, entrySeconds + exitSeconds, entryFuel, exitFuel,
            Math.Max(0d, boxSeconds - flowDuration), flowDuration / addedLiters, pitExit.CapturedAtUtc);
    }

    private static bool HasCompatibleStopClocks(PitServiceRouteCheckpoint entry, PitServiceRouteCheckpoint exit)
    {
        // Both trackers measure wall time. A replay speed change or pause can
        // make those durations unusable when the SDK clock shows a mismatch.
        if (entry.SessionTimeSeconds is not { } from || exit.SessionTimeSeconds is not { } to)
        {
            return true;
        }

        var elapsed = (exit.CapturedAtUtc - entry.CapturedAtUtc).TotalSeconds;
        return double.IsFinite(to - from) && to > from
            && Math.Abs((to - from) - elapsed) <= Math.Max(0.5d, elapsed * 0.10d);
    }

    private static bool TryFuelOnlyFlow(PitServiceStationaryServiceObservation service, DateTimeOffset boxEntry,
        DateTimeOffset boxExit, out double flowDuration, out double addedLiters)
    {
        flowDuration = service.FuelFlowDurationSeconds.GetValueOrDefault();
        addedLiters = service.PositiveFuelAddedLiters.GetValueOrDefault();
        return double.IsFinite(flowDuration) && flowDuration > 0d
            && double.IsFinite(addedLiters) && addedLiters > 0d
            && service.SawPitStall && service.SawServiceActive && !service.SawRepair
            && service.SampleCount >= 3 && service.MaxFrameGapSeconds is > 0d and <= 2d
            && !service.RequestChangedDuringService
            && service.RequestChangeClassification != PitServiceRequestChangeClassifications.MaterialMutation
            && service.EntryRequest is { Fuel: true, RequestedTireCount: 0, Tearoff: false, FastRepair: false }
            && service.EntryRawFlags is { } flags && PitServiceRequestFlags.IsFuelOnly(flags)
            && service.TireSetsUsedDelta is null or 0
            && service.TeamOrLocalFastRepairsUsedDelta is null or 0
            && service.TireCounterDelta is not
            {
                LeftFrontTiresUsed: > 0
            } and not { RightFrontTiresUsed: > 0 } and not { LeftRearTiresUsed: > 0 } and not { RightRearTiresUsed: > 0 }
            && service.QualificationFlags is { } flagsList
            && flagsList.All(flag => flag == "request-cleared-at-completion")
            && service.FuelFlowStartedAtUtc is { } flowStart && flowStart >= boxEntry
            && service.FuelFlowEndedAtUtc is { } flowEnd && flowEnd <= boxExit
            && flowEnd > flowStart && flowDuration <= (boxExit - boxEntry).TotalSeconds;
    }
}

internal static class TrackMapPitRejoinCalculator
{
    public static TrackMapPitRejoinProjection? Project(double localProgress, double currentFuelLiters,
        double effectiveCapacityLiters, double selectedFuelLiters, double fuelBurnLitersPerLap,
        double referenceLapSeconds, IReadOnlyList<PitRejoinStopTiming> timings, string source)
    {
        if (!IsProgress(localProgress) || !double.IsFinite(currentFuelLiters) || currentFuelLiters < 0d
            || !IsPositive(effectiveCapacityLiters) || currentFuelLiters > effectiveCapacityLiters
            || !IsPositive(selectedFuelLiters) || !IsPositive(fuelBurnLitersPerLap) || !IsPositive(referenceLapSeconds))
        {
            return null;
        }

        var samples = new List<(double UnwrappedProgress, double AddedLiters, double ElapsedSeconds)>(timings.Count);
        foreach (var timing in timings)
        {
            var approachLaps = Normalize(timing.PitEntryProgress - localProgress);
            var fuelAtBox = currentFuelLiters - approachLaps * fuelBurnLitersPerLap - timing.EntryToBoxFuelUsedLiters;
            if (fuelAtBox < 0d)
            {
                return null;
            }

            // The chosen amount is a request. At the box the actual delivery
            // cannot exceed the measured open space under the session cap.
            var added = Math.Min(selectedFuelLiters, effectiveCapacityLiters - fuelAtBox);
            if (added <= 0d || fuelAtBox + added <= timing.BoxToExitFuelUsedLiters)
            {
                return null;
            }

            var elapsed = approachLaps * referenceLapSeconds + timing.PitLaneSeconds
                + timing.StationaryOverheadSeconds + added * timing.SecondsPerLiter;
            var unwrapped = timing.PitExitProgress - elapsed / referenceLapSeconds;
            if (double.IsFinite(unwrapped) && IsPositive(elapsed))
            {
                samples.Add((unwrapped, added, elapsed));
            }
        }

        if (samples.Count == 0)
        {
            return null;
        }

        // Normalize all estimates around one observed route before measuring
        // the spread. A strip crossing the timing line stays contiguous.
        var anchor = samples[0].UnwrappedProgress;
        var order = samples
            .Select(sample => (UnwrappedProgress: anchor + Normalize(sample.UnwrappedProgress - anchor + 0.5d) - 0.5d,
                sample.AddedLiters, sample.ElapsedSeconds))
            .OrderBy(sample => sample.UnwrappedProgress)
            .ToArray();
        var typical = order[order.Length / 2];
        var progress = Normalize(typical.UnwrappedProgress);
        var width = order[^1].UnwrappedProgress - order[0].UnwrappedProgress;
        if (width >= 0.5d)
        {
            return null;
        }

        var hasRange = width > 0d;
        return new TrackMapPitRejoinProjection(progress,
            hasRange ? progress + (order[0].UnwrappedProgress - typical.UnwrappedProgress) : null,
            hasRange ? progress + (order[^1].UnwrappedProgress - typical.UnwrappedProgress) : null,
            selectedFuelLiters, typical.AddedLiters, typical.ElapsedSeconds, source)
        {
            ReferenceLapSeconds = referenceLapSeconds
        };
    }

    internal static bool IsProgress(double progress) => double.IsFinite(progress) && progress is >= 0d and <= 1d;

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0d;

    private static double Normalize(double progress) => progress - Math.Floor(progress);
}
