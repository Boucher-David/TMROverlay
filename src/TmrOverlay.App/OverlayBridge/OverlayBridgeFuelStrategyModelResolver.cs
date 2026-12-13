using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.OverlayBridge;

/// <summary>
/// Routes Fuel through Core's single source-selection boundary. The direct local model remains
/// authoritative whenever it is usable; a current, complete Bridge projection is considered only
/// by <see cref="FuelStrategyCalculator.FromSelectedSource"/> after that Core check.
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
