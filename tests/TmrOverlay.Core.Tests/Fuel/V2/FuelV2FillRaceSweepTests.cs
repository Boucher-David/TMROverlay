using System.Text.Json;
using TmrOverlay.Core.Fuel.V2;
using Xunit;

namespace TmrOverlay.Core.Tests.Fuel.V2;

public sealed class FuelV2FillRaceSweepTests
{
    [Fact]
    public void ShortFills_ReplayEachDecisionUsingThisPlansMeasuredArrivalFuel()
    {
        var outcomes = new List<Outcome>();
        for (var seed = 0; seed < 1024; seed++)
        {
            var race = Generate(seed);
            foreach (var policy in Enum.GetValues<FillPolicy>())
            {
                outcomes.Add(Replay(race, policy));
            }
        }

        Assert.Equal(3072, outcomes.Count);
        var staged = outcomes.Where(row => row.Policy == FillPolicy.V2).ToArray();
        Assert.All(staged, row => Assert.False(row.Dry));
        Assert.All(staged, row => Assert.True(row.ShortFills > 0));
        Assert.Contains(outcomes, row => row.Policy == FillPolicy.Point && row.Dry);

        var directory = Environment.GetEnvironmentVariable("TMR_FUEL_OBSERVER_BENCHMARK_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            File.WriteAllLines(Path.Combine(directory, "fill-race-sweep.jsonl"),
                outcomes.Select(row => JsonSerializer.Serialize(row)));
        }
    }

    private static Outcome Replay(Race race, FillPolicy policy)
    {
        var fuel = 0d;
        var shortFills = 0;
        var held = 0;
        var dry = false;
        var missedReserve = 0;
        var totalFuel = 0d;
        var totalRequestedBelowFull = 0d;
        foreach (var leg in race.Legs)
        {
            var tankRoom = race.Capacity - fuel;
            double? advised = policy switch
            {
                FillPolicy.V2 => FuelV2FillTargetCalculator.Estimate(new FuelV2FillTargetInputs(fuel, race.Capacity,
                    leg.UpperDistance, leg.UpperBurn, race.Reserve, leg.KnownUnderdelivery,
                    leg.HorizonQualified))?.RequestedAddLiters,
                FillPolicy.Point => Math.Clamp(leg.ExpectedDistance * leg.ExpectedBurn + race.Reserve - fuel, 0d, tankRoom),
                _ => tankRoom
            };
            held += advised is null ? 1 : 0;
            var request = advised ?? tankRoom;
            if (request < tankRoom - 0.001d)
            {
                shortFills++;
                totalRequestedBelowFull += tankRoom - request;
            }

            var delivered = Math.Max(0d, request - leg.ActualUnderdelivery);
            totalFuel += delivered;
            fuel += delivered - leg.ActualBurn;
            if (fuel < 0d)
            {
                dry = true;
                break;
            }

            missedReserve += fuel < race.Reserve ? 1 : 0;
        }

        return new Outcome(race.Seed, race.Hours, race.Family, policy, race.Legs.Length, shortFills, held, dry, missedReserve,
            totalFuel, totalRequestedBelowFull);
    }

    private static Race Generate(int seed)
    {
        var random = new Random(693100 + seed);
        var hours = new[] { 4, 6, 12, 24 }[seed % 4];
        var family = new[] { "stable", "cautions", "changing-grip", "slow-mixed-service" }[(seed / 4) % 4];
        var capacity = 65d + random.NextDouble() * 45d;
        var baseline = 2.6d + random.NextDouble() * 1.1d;
        var reserve = 2d + random.NextDouble();
        var laps = (int)(hours * 3600d / (86d + random.NextDouble() * 39d));
        var legs = new List<Leg>();
        while (laps > 0)
        {
            var expected = baseline * (family == "changing-grip" && legs.Count % 3 == 2 ? 1.045d : 1d);
            var upper = expected * (family == "changing-grip" ? 1.081d : 1.045d);
            var deliveryLossBound = legs.Count > 0 && family == "slow-mixed-service" ? 1.5d : 0d;
            var limit = (int)((capacity - reserve - deliveryLossBound) / upper) - 1;
            var distance = Math.Min(laps, random.Next(Math.Max(4, limit / 2), limit + 1));
            // The last leg can add a scoring crossing in a timed race.
            var extraPossible = distance == laps && seed % 3 == 0;
            var actualDistance = distance + (extraPossible && seed % 2 == 0 ? 1 : 0);
            var actualBurn = 0d;
            for (var lap = 0; lap < actualDistance; lap++)
            {
                var factor = family == "cautions" && (lap + legs.Count) % 9 < 3
                    ? 0.43d : 0.98d + random.NextDouble() * (family == "changing-grip" ? 0.10d : 0.063d);
                actualBurn += expected * factor;
            }

            var actualUnderdelivery = deliveryLossBound * random.NextDouble();
            legs.Add(new Leg(distance, distance + (extraPossible ? 1 : 0), expected, upper, deliveryLossBound,
                actualBurn, actualUnderdelivery, (seed + legs.Count) % 31 != 0));
            laps -= distance;
        }

        return new Race(seed, hours, family, capacity, reserve, legs.ToArray());
    }

    private enum FillPolicy { V2, Point, Full }

    private sealed record Race(int Seed, int Hours, string Family, double Capacity, double Reserve, Leg[] Legs);

    private sealed record Leg(int ExpectedDistance, int UpperDistance, double ExpectedBurn, double UpperBurn,
        double KnownUnderdelivery, double ActualBurn, double ActualUnderdelivery, bool HorizonQualified);

    private sealed record Outcome(int Seed, int Hours, string Family, FillPolicy Policy, int Legs, int ShortFills,
        int Holds, bool Dry, int MissedReserve, double TotalFuelDelivered, double RequestedBelowFull);
}
