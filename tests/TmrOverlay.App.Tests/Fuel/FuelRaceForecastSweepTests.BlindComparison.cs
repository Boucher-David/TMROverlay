using System.Text.Json;
using Xunit;

namespace TmrOverlay.App.Tests.Fuel;

public sealed partial class FuelRaceForecastSweepTests
{
    [Fact]
    public void BlindComparisonExportsObservationsSeparatelyFromOutcomesAndProductionForecasts()
    {
        const int challengeRaces = 512;
        var directory = Environment.GetEnvironmentVariable("TMR_FUEL_BENCHMARK_DIRECTORY");
        var observations = new List<string>(challengeRaces * 2);
        var answers = new List<string>(challengeRaces * 2);
        for (var index = 0; index < challengeRaces; index++)
        {
            var race = Generate(index * 17 % ScenarioCount);
            var actual = ObserveFinish(race);
            foreach (var withHistory in new[] { false, true })
            {
                var id = $"race-{index:D3}-{(withHistory ? "history" : "empty")}";
                var built = Predict(race, withHistory);
                observations.Add(JsonSerializer.Serialize(new
                {
                    id,
                    raceDurationSeconds = race.DurationSeconds > 0 ? (int?)race.DurationSeconds : null,
                    totalRaceLaps = race.FixedTotal,
                    publishedLocalLapsRemaining = race.PublishedRemainingLaps,
                    clockSeconds = race.DurationSeconds > 0 ? race.ClockRemaining : (double?)null,
                    localProgressLaps = race.LocalProgress,
                    leaderProgressLaps = race.LeaderProgress,
                    localExpectedPaceSeconds = race.LocalPace,
                    leaderLastObservedPaceSeconds = race.ObservedLeaderPace * (race.PaceContaminated ? 1.23d : 1d),
                    leaderCleanPaceSeconds = race.ObservedLeaderPace,
                    paceTransition = race.PaceContaminated,
                    liveGreenBurnLiters = race.AcceptedSamples,
                    exactHistoryNormalLiters = withHistory ? race.HistoryBurnLiters : (double?)null,
                    tankLiters = race.TankFuelLiters,
                    capacityLiters = race.EffectiveCapacityLiters,
                    reserveLiters = race.ReserveLiters
                }));
                answers.Add(JsonSerializer.Serialize(new
                {
                    id,
                    truth = new { crossings = actual.Crossings, fuelLiters = actual.BurnLiters },
                    v1 = new
                    {
                        crossings = built.V1Laps is { } laps ? (int?)Math.Ceiling(laps - Epsilon) : null,
                        fuelLiters = built.V1Burn,
                        canAdvise = built.V1CanDriveAdvice
                    },
                    v2 = new
                    {
                        crossings = built.V2LapBudget.PrimaryLapsRemaining,
                        fuelLiters = built.V2Burn,
                        canAdvise = built.V2CanDriveAdvice
                    }
                }));
            }
        }

        Assert.Equal(challengeRaces * 2, observations.Count);
        Assert.Equal(observations.Count, answers.Count);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            File.WriteAllLines(Path.Combine(directory, "blind-observations.jsonl"), observations);
            File.WriteAllLines(Path.Combine(directory, "blind-answers.jsonl"), answers);
        }

        output.WriteLine($"{challengeRaces} distinct race seeds, each with the same live observations in both history modes.");
    }
}
