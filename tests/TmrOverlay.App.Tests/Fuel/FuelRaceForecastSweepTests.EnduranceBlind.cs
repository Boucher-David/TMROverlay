using System.IO.Compression;
using System.Text.Json;

namespace TmrOverlay.App.Tests.Fuel;

public sealed partial class FuelRaceForecastSweepTests
{
    private static void ExportEnduranceBlindCases(int hours, EnduranceHorizon horizon, IReadOnlyList<EnduranceOutcome> rows)
    {
        var directory = Environment.GetEnvironmentVariable("TMR_FUEL_BENCHMARK_DIRECTORY");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var filename = $"endurance-{hours}h-{horizon}";
        using var observationWriter = OpenCompressedWriter(Path.Combine(directory, filename + "-observations.jsonl.gz"));
        using var outcomeWriter = OpenCompressedWriter(Path.Combine(directory, filename + "-outcomes.jsonl.gz"));
        foreach (var row in rows)
        {
            var frame = row.Frame;
            observationWriter.WriteLine(JsonSerializer.Serialize(new
            {
                id = frame.Index,
                raceDurationSeconds = frame.DurationSeconds,
                totalRaceLaps = frame.FixedTotal,
                publishedLocalLapsRemaining = frame.PublishedRemainingLaps,
                clockSeconds = frame.ClockRemaining,
                localProgressLaps = frame.LocalProgress,
                leaderProgressLaps = frame.LeaderProgress,
                localExpectedPaceSeconds = frame.LocalPace,
                leaderLastObservedPaceSeconds = row.Pace.ObservedSeconds,
                leaderCleanPaceSeconds = row.Pace.CleanSeconds,
                paceTransition = frame.PaceContaminated,
                liveGreenBurnLiters = frame.AcceptedSamples,
                exactHistoryNormalLiters = frame.HistoryBurnLiters,
                tankLiters = frame.TankFuelLiters,
                capacityLiters = frame.EffectiveCapacityLiters,
                reserveLiters = frame.ReserveLiters
            }));
            outcomeWriter.WriteLine(JsonSerializer.Serialize(new
            {
                id = frame.Index,
                truth = new { crossings = row.Truth.Crossings, fuelLiters = row.Truth.BurnLiters },
                cold = ExportForecast(row.NoHistory),
                warm = ExportForecast(row.ExactHistory)
            }));
        }

        static StreamWriter OpenCompressedWriter(string path) =>
            new(new GZipStream(File.Create(path), CompressionLevel.Fastest));

        static object ExportForecast(Forecast forecast) => new
        {
            crossings = forecast.V2LapBudget.PrimaryLapsRemaining,
            fuelLiters = forecast.V2Burn,
            canAdvise = forecast.V2CanDriveAdvice
        };
    }
}
