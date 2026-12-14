using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.PitService;

internal sealed record PitServiceFuelComparison(double? SelectedLiters, double? RequiredLiters, string State)
{
    public const string Sufficient = "sufficient";
    public const string Shortfall = "shortfall";

    public static PitServiceFuelComparison From(
        LiveTelemetrySnapshot snapshot,
        DateTimeOffset now,
        Func<HistoricalComboIdentity, SessionHistoryLookupResult> lookupHistory,
        bool fuelV2Enabled)
    {
        var pit = snapshot.CompleteModels().PitService;
        var selected = pit.Request.SelectedFuelLiters;
        if (selected is null)
        {
            return new(null, null, pit.Request.Fuel ? "amount-unavailable" : "not-selected");
        }

        if (OverlayAvailabilityEvaluator.NormalizeSessionKind(
                OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot)) != OverlaySessionKind.Race)
        {
            return new(selected, null, "non-race");
        }

        if (PitServiceStatusFormatter.IsServiceActive(pit))
        {
            return new(selected, null, "service-active");
        }

        // The Fuel V2 presenter currently exposes factual range only.
        if (fuelV2Enabled
            || !snapshot.HasFrameForCurrentContext
            || !snapshot.HasSessionInfoForCurrentCollection)
        {
            return new(selected, null, "recommendation-unavailable");
        }

        var strategy = LiveFuelStrategyModel.From(snapshot, now, lookupHistory).Strategy;
        if (strategy is null || !FuelStrategyCalculator.HasMeasuredRaceFuelNeed(strategy))
        {
            return new(selected, null, "recommendation-unavailable");
        }

        if (strategy.AdditionalFuelNeededLiters is not { } required || !FuelStrategyCalculator.NeedsRefuel(required))
        {
            return new(selected, null, "no-refuel-needed");
        }

        // V1 Need spans the race. It represents a next-stop amount only
        // when one stop can supply the full measured requirement.
        if (strategy.PlannedStopCount != 1)
        {
            return new(selected, null, strategy.PlannedStopCount is > 1 ? "multiple-stops" : "recommendation-unavailable");
        }

        return new(selected, required,
            FuelStrategyCalculator.NeedsRefuel(required - selected.Value) ? Shortfall : Sufficient);
    }
}
