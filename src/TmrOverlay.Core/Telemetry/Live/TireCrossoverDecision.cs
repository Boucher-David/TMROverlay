namespace TmrOverlay.Core.Telemetry.Live;

internal sealed record TireCrossoverReport(
    string Status,
    string Evidence,
    string SurfaceTrend,
    int WetCars,
    int SlickCars,
    int ConfirmedSwitches,
    double? WetMinusSlickSeconds,
    double? SlickSlowdownSeconds,
    double? ProjectedWetMinusSlickSeconds,
    double? NetSecondsSaved,
    string Reason)
{
    public bool ActionRecommended =>
        Reason == "compared_with_staying_out" && NetSecondsSaved >= TireCrossoverDecision.MinimumStopBenefitSeconds;

    public TireCrossoverAudit? Audit { get; init; }
}

internal sealed record TireCrossoverAudit(
    int FocusCarIdx, string CarModel, int? TrackWetness, double? RainAtStartFinish,
    bool PaceConfirmed, double? PriorWetMinusSlickSeconds, TireStopComparison? Stop,
    IReadOnlyList<TireComparatorLap> Laps, int? SdkTick = null,
    int? SessionInfoUpdate = null, double? SessionSeconds = null);

internal sealed record TireComparatorLap(
    int CarIdx, bool Wet, double LapSeconds, double CompletedAtSessionSeconds, bool VerifiedSwitch);

internal readonly record struct TirePaceComparison(
    double WetMinusSlickSeconds, int WetCars, int SlickCars, int ConfirmedSwitches);

internal readonly record struct TireStopComparison(
    bool LocalCarOnWets, bool AlternativeAllowed, bool PitWindowOpen,
    int RemainingLaps, double ConservativeLossSeconds);

internal static class TireCrossoverDecision
{
    private const double MinimumPaceMarginSeconds = 0.8;
    internal const double MinimumStopBenefitSeconds = 5;

    public static TireCrossoverReport Evaluate(
        string surfaceTrend, int wetCars, int slickCars, int switches, double? slickSlowdown,
        TirePaceComparison? live = null, double? previousWetMinusSlick = null,
        bool paceConfirmed = false, double? projectedWetMinusSlick = null,
        TireStopComparison? stop = null)
    {
        var report = new TireCrossoverReport(
            "Watching tire pace", "surface_only", surfaceTrend, wetCars, slickCars, switches,
            live?.WetMinusSlickSeconds, slickSlowdown, projectedWetMinusSlick, null,
            "waiting_for_comparable_clean_laps");

        if (live is { } current)
        {
            var delta = current.WetMinusSlickSeconds;
            var margin = Math.Abs(delta);
            var previous = previousWetMinusSlick;
            var surfaceSupportsCrossing = surfaceTrend == "drying" && (delta >= 0 || previous < 0)
                || surfaceTrend == "wetting" && (delta <= 0 || previous > 0);
            if (previous is { } prior && surfaceSupportsCrossing && paceConfirmed
                && Math.Abs(prior) >= MinimumPaceMarginSeconds && margin >= MinimumPaceMarginSeconds
                && Math.Sign(prior) != Math.Sign(delta))
            {
                report = report with { Status = delta > 0 ? "Crossover to slicks observed" : "Crossover to wets observed" };
            }
            else if (previous is { } startingAdvantage && surfaceSupportsCrossing
                && Math.Abs(startingAdvantage) - margin >= MinimumPaceMarginSeconds
                && Math.Sign(startingAdvantage) == Math.Sign(delta))
            {
                report = report with { Status = "Crossover approaching" };
            }
            else if (margin >= MinimumPaceMarginSeconds && paceConfirmed)
            {
                report = report with { Status = delta > 0 ? "Slicks faster" : "Wets faster" };
            }

            report = report with { Evidence = "observed_pace", Reason = "waiting_for_verified_stop_comparison" };
            if (paceConfirmed && margin >= MinimumPaceMarginSeconds
                && stop is { AlternativeAllowed: true, PitWindowOpen: true, RemainingLaps: > 0 } plan
                && double.IsFinite(plan.ConservativeLossSeconds) && plan.ConservativeLossSeconds > 0
                && (delta > 0) == plan.LocalCarOnWets)
            {
                var benefit = (margin - MinimumPaceMarginSeconds) * plan.RemainingLaps - plan.ConservativeLossSeconds;
                return report with
                {
                    Status = benefit >= MinimumStopBenefitSeconds
                        ? delta > 0 ? "Slick stop favored now" : "Wet stop favored now"
                        : "Stay out on current tires",
                    NetSecondsSaved = benefit,
                    Reason = "compared_with_staying_out"
                };
            }

            return report;
        }

        if (projectedWetMinusSlick is { } projected && Math.Abs(projected) >= MinimumPaceMarginSeconds)
        {
            return report with
            {
                Status = projected > 0 ? "Slicks projected faster" : "Wets projected faster",
                Evidence = "historical_projection",
                Reason = "waiting_for_live_comparator"
            };
        }

        if (wetCars == 0 && slickCars > 0 && slickSlowdown >= MinimumPaceMarginSeconds)
        {
            return report with
            {
                Status = surfaceTrend == "wetting" ? "Wet option worth assessing" : "Slick pace degrading",
                Evidence = "observed_slowdown",
                Reason = "no_live_wet_comparator"
            };
        }

        return report;
    }
}
