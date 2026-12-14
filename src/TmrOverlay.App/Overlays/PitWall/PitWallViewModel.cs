using TmrOverlay.App.Overlays.Flags;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.PitWall;

internal static class PitWallViewModel
{
    public static PitWallModel From(LiveTelemetrySnapshot snapshot, DateTimeOffset now, string unitSystem)
    {
        var availability = OverlayAvailabilityEvaluator.FromSnapshot(snapshot, now);
        var session = snapshot.Context.Session;
        var sessionKey = FormattableString.Invariant($"{snapshot.StartedAtUtc:O}/{session.SubSessionId}/{session.SessionId}/{session.SessionNum ?? session.CurrentSessionNum}");
        var telemetryAge = availability.TelemetryAgeSeconds is { } age ? Math.Max(0, age) : (double?)null;
        if (!availability.IsAvailable || !snapshot.HasFrameForCurrentContext || !snapshot.HasSessionInfoForCurrentCollection)
        {
            var status = availability.Reason switch
            {
                OverlayAvailabilityReason.Disconnected => "Waiting for iRacing",
                OverlayAvailabilityReason.StaleTelemetry => "Timing delayed",
                _ => "Waiting for session telemetry"
            };
            return new PitWallModel(sessionKey, status, unitSystem, telemetryAge, null, null, null, 0, null, null, [], null);
        }

        var models = snapshot.Models;
        var rows = models.Timing.OverallRows
            .Where(row => row.CarIdx >= 0 && row.HasTiming)
            .Select(TimingRow)
            .ToArray();
        var directory = models.DriverDirectory;
        var playerId = directory.PlayerCarIdx ?? models.Reference.PlayerCarIdx;
        var player = directory.Drivers.FirstOrDefault(driver => driver.CarIdx == playerId);
        var teamCarId = playerId is >= 0 && player?.IsSpectator != true ? playerId : null;
        var hasLocalPitContext = teamCarId.HasValue && LiveLocalStrategyContext.ForPitService(snapshot, now).IsAvailable;
        var localCar = hasLocalPitContext ? LocalCar(teamCarId!.Value, models) : null;
        var flags = FlagsOverlayViewModel.ForDisplay(snapshot, now, includeLocalDriverFlags: false);
        var sessionInfo = new PitWallSession(
            models.Session.SessionName ?? models.Session.SessionType,
            models.Session.TrackDisplayName,
            NonNegative(models.Session.SessionTimeSeconds),
            NonNegative(models.Session.SessionTimeRemainSeconds),
            models.Session.SessionLapsRemain is >= 0 and < 1000 ? models.Session.SessionLapsRemain : null,
            FlagsOverlayViewModel.FormatSessionState(models.Session),
            flags.IsWaiting || (flags.RawFlags is null && flags.Flags.Count == 0) ? null : flags.Status,
            models.Weather.TrackWetnessLabel);
        return new PitWallModel(
            sessionKey,
            rows.Length == 0 ? "Waiting for timing" : "Timing current",
            unitSystem,
            telemetryAge,
            sessionInfo,
            teamCarId,
            models.Reference.FocusCarIdx,
            models.Coverage.RosterCount,
            player?.CarNumber,
            player?.DriverName,
            rows,
            localCar)
        {
            TireCrossover = snapshot.TireCrossover,
            CompetitorStrategy = PitWallCompetitorStrategy.From(snapshot.CompetitorStints, models.Reference.FocusCarIdx)
        };
    }

    private static PitWallTimingRow TimingRow(LiveTimingRow row) => new(
        row.CarIdx,
        row.CarNumber,
        row.DriverName,
        row.CarClass,
        row.CarClassName,
        row.OverallPosition is > 0 ? row.OverallPosition : null,
        row.ClassPosition is > 0 ? row.ClassPosition : null,
        row.GapEvidence.IsUsable ? NonNegative(row.GapSecondsToClassLeader) : null,
        row.GapEvidence.IsUsable ? NonNegative(row.GapLapsToClassLeader) : null,
        row.LastLapTimeSeconds is > 0 ? NonNegative(row.LastLapTimeSeconds) : null,
        row.LapCompleted is >= 0 ? row.LapCompleted : null,
        row.OnPitRoad);

    private static PitWallLocalCar LocalCar(int carIdx, LiveRaceModels models)
    {
        var fuel = models.FuelPit;
        var pit = models.PitService;
        var request = pit.Request;
        return new PitWallLocalCar(
            carIdx,
            fuel.FuelLevelEvidence.IsUsable ? NonNegative(fuel.Fuel.FuelLevelLiters) : null,
            fuel.MeasuredBurnEvidence.IsUsable ? NonNegative(fuel.Fuel.MeasuredFuelPerLapAverageLiters) : null,
            pit.HasData && (pit.PitstopActive || pit.PlayerCarInPitStall),
            pit.HasData && request.Fuel ? NonNegative(request.FuelLiters) : null,
            pit.HasData && request.RequestedTireCount > 0 ? request.RequestedTireCount : null,
            pit.HasData && request.FastRepair,
            pit.HasData ? NonNegative(pit.Repair.RequiredSeconds) : null,
            pit.HasData ? NonNegative(pit.Repair.OptionalSeconds) : null);
    }

    private static double? NonNegative(double? value) =>
        value is { } number && double.IsFinite(number) && number >= 0 ? number : null;
}

internal sealed record PitWallModel(
    string SessionKey,
    string Status,
    string UnitSystem,
    double? TelemetryAgeSeconds,
    PitWallSession? Session,
    int? TeamCarIdx,
    int? CameraCarIdx,
    int RosterCount,
    string? TeamCarNumber,
    string? TeamDriverName,
    IReadOnlyList<PitWallTimingRow> Timing,
    PitWallLocalCar? LocalCar)
{
    public TireCrossoverReport? TireCrossover { get; init; }
    public PitWallCompetitorStrategy? CompetitorStrategy { get; init; }
}

internal sealed record PitWallSession(
    string? Name,
    string? Track,
    double? ElapsedSeconds,
    double? TimeRemainingSeconds,
    int? LapsRemaining,
    string? Phase,
    string? Flags,
    string? Surface);

internal sealed record PitWallTimingRow(
    int CarIdx,
    string? CarNumber,
    string? DriverName,
    int? CarClass,
    string? ClassName,
    int? OverallPosition,
    int? ClassPosition,
    double? ClassGapSeconds,
    double? ClassGapLaps,
    double? LastLapSeconds,
    int? CompletedLaps,
    bool? OnPitRoad);

internal sealed record PitWallLocalCar(
    int CarIdx,
    double? FuelLiters,
    double? MeasuredBurnLitersPerLap,
    bool InService,
    double? RequestedFuelLiters,
    int? RequestedTires,
    bool FastRepairRequested,
    double? RequiredRepairSeconds,
    double? OptionalRepairSeconds);
