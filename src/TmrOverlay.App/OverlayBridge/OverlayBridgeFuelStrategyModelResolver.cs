using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.OverlayBridge;

/// <summary>
/// Resolves the Fuel display from the strict local strategy model, a verified factual local pit
/// readout, or an accepted remote team car. Core owns the strategy source selection.
/// </summary>
internal static class OverlayBridgeFuelStrategyModelResolver
{
    public static LiveFuelStrategyModel Resolve(
        LiveTelemetrySnapshot snapshot,
        DateTimeOffset now,
        Func<HistoricalComboIdentity, SessionHistoryLookupResult> lookupHistory,
        IOverlayBridgeFuelInputSource fuelInputSource)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(lookupHistory);
        ArgumentNullException.ThrowIfNull(fuelInputSource);

        // Preserve existing local behavior and its history path exactly. In particular, the
        // normal local model is resolved before we look at Bridge facts.
        var local = LiveFuelStrategyModel.From(snapshot, now, lookupHistory);
        if (local.IsAvailable)
        {
            return local;
        }

        var display = LiveLocalStrategyContext.ForFuelV1Display(snapshot, now);
        if (display.IsActiveLocalPitService && snapshot.LatestSample is { } sample)
        {
            var fuel = snapshot.Fuel.HasValidFuel ? snapshot.Fuel : snapshot.CompleteModels().FuelPit.Fuel;
            double? range = fuel.FuelPerLapLiters is > 0d and var burn
                && double.IsFinite(burn)
                && fuel.MeasuredFuelPerLapSampleCount > 0
                ? sample.FuelLevelLiters / burn
                : null;
            return new LiveFuelStrategyModel(
                IsAvailable: true,
                Status: display.StatusText,
                Reason: display.Reason,
                History: SessionHistoryLookupResult.Empty(snapshot.Combo),
                Strategy: null,
                PitFuel: new LocalPitFuelDisplay(
                    sample.FuelLevelLiters,
                    range,
                    OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot)));
        }

        var remoteProjection = fuelInputSource.ObserveFuelInput(now);
        var remoteStrategy = FuelStrategyCalculator.FromSelectedSource(
            snapshot,
            now,
            SessionHistoryLookupResult.Empty(snapshot.Combo),
            remoteProjection);
        if (remoteStrategy is null)
        {
            return local;
        }

        // Remote Active Team Car calculations intentionally receive empty local history from
        // Core. The result remains bounded to remote fuel/burn/range rather than inventing local
        // race/session strategy guidance.
        return new LiveFuelStrategyModel(
            IsAvailable: true,
            Status: remoteStrategy.Status,
            Reason: "remote_active_team_car",
            History: SessionHistoryLookupResult.Empty(snapshot.Combo),
            Strategy: remoteStrategy);
    }
}
