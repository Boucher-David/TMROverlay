namespace TmrOverlay.Core.Fuel.V2;

/// <summary>Sizes fuel to the next verified opportunity to refuel, or to the finish.</summary>
internal static class FuelV2FillTargetCalculator
{
    private const double Tolerance = 0.000001d;

    public static FuelV2FillTarget? Estimate(FuelV2FillTargetInputs input)
    {
        if (!input.HorizonQualified
            || !double.IsFinite(input.MaximumDistanceLaps) || input.MaximumDistanceLaps <= 0d
            || !double.IsFinite(input.UpperBurnLitersPerLap) || input.UpperBurnLitersPerLap <= 0d
            || !double.IsFinite(input.ReserveLiters) || input.ReserveLiters < 0d)
        {
            return null;
        }

        var target = input.MaximumDistanceLaps * input.UpperBurnLitersPerLap + input.ReserveLiters;
        var request = RequestToReach(target, input.ArrivalFuelLiters, input.EffectiveCapacityLiters,
            input.MaximumUnderdeliveryLiters);
        return request is { } liters
            ? new FuelV2FillTarget(target, liters,
                Math.Max(0d, input.EffectiveCapacityLiters - input.ArrivalFuelLiters - liters))
            : null;
    }

    internal static double? RequestToReach(double exitTarget, double arrivalFuel, double capacity, double underDelivery)
    {
        if (!double.IsFinite(exitTarget) || exitTarget < 0d || !double.IsFinite(capacity) || capacity <= 0d
            || !double.IsFinite(arrivalFuel) || arrivalFuel < 0d || arrivalFuel > capacity
            || !double.IsFinite(underDelivery) || underDelivery < 0d)
        {
            return null;
        }

        if (exitTarget <= arrivalFuel + Tolerance)
        {
            return 0d;
        }

        var needed = exitTarget - arrivalFuel + underDelivery;
        var room = capacity - arrivalFuel;
        return needed <= room + Tolerance ? Math.Min(needed, room) : null;
    }
}

internal sealed record FuelV2FillTargetInputs(double ArrivalFuelLiters, double EffectiveCapacityLiters,
    double MaximumDistanceLaps, double UpperBurnLitersPerLap, double ReserveLiters, double MaximumUnderdeliveryLiters,
    bool HorizonQualified);

internal sealed record FuelV2FillTarget(double ExitTargetLiters, double RequestedAddLiters, double LitersBelowFullFill);
