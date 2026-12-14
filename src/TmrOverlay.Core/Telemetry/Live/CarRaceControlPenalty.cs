using TmrOverlay.Core.Overlays;

namespace TmrOverlay.Core.Telemetry.Live;

internal sealed record CarRaceControlPenalty(int CarIdx, string Kind, string Label, string Symbol, int SessionFlags)
{
    public string Source => "CarIdxSessionFlags";

    public static IReadOnlyDictionary<int, CarRaceControlPenalty>? ReadCurrent(
        LiveTelemetrySnapshot snapshot,
        DateTimeOffset now,
        bool enabled)
    {
        if (!enabled || !snapshot.HasFrameForCurrentContext
            || snapshot.LatestSample is not { AllCars: { } cars } sample
            || (now - sample.CapturedAtUtc).Duration() > OverlayAvailabilityEvaluator.DefaultFreshTelemetryWindow)
        {
            return null;
        }

        Dictionary<int, CarRaceControlPenalty>? penalties = null;
        foreach (var car in cars)
        {
            if (car.SessionFlags is not { } flags)
            {
                continue;
            }

            var penalty = Decode(car.CarIdx, flags);
            if (penalty is not null)
            {
                (penalties ??= [])[car.CarIdx] = penalty;
            }
        }

        return penalties;
    }

    private static CarRaceControlPenalty? Decode(int carIdx, int flags)
    {
        if ((flags & LiveRaceControlFlags.Disqualify) != 0)
        {
            return new(carIdx, "disqualified", "Disqualified", "X", flags);
        }

        if ((flags & LiveRaceControlFlags.Repair) != 0)
        {
            return new(carIdx, "repair", "Meatball", "R", flags);
        }

        if ((flags & LiveRaceControlFlags.Black) != 0)
        {
            return new(carIdx, "black-flag", "Black flag", "B", flags);
        }

        return (flags & LiveRaceControlFlags.Furled) != 0
            ? new(carIdx, "warning", "Warning", "!", flags)
            : null;
    }
}
