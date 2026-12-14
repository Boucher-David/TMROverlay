using System.Text.Json;
using TmrOverlay.Core.Fuel.V2;
using Xunit;

namespace TmrOverlay.Core.Tests.Fuel.V2;

public sealed class FuelV2ObserverReplayTests
{
    [Fact]
    public void SpotterObservations_OnlyUsePastStopsAndSameEntryCheckpoint()
    {
        var progress = new FuelV2ObservedDistance(10d, 2d);
        var input = new FuelV2SpotterInputs("race-a", "car-a", progress, 80d, true, true, true,
            Enumerable.Repeat(new FuelV2SpotterHistorySample(3d, 1d, 75d, 72d, 3d, 25d, 25d), 6).ToArray(),
            [new("race-a", "car-a", new(8d, 2d), 27d), new("race-a", "car-a", new(11d, 2d), 50d),
                new("race-a", "car-b", new(9d, 2d), 50d)]);
        var historical = Assert.IsType<FuelV2SpotterForecast>(FuelV2SpotterForecastCalculator.Estimate(input));
        Assert.Equal(FuelV2SpotterSource.HistoricalGrid, historical.Source);
        Assert.Equal(40d / 3d, historical.ExpectedLaps, 6);

        var checkpoint = new FuelV2SpotterLocalCheckpoint("race-a", "car-a", new(8d, 1d), 16d, [3d, 3d, 3d]);
        var split = Assert.IsType<FuelV2SpotterForecast>(FuelV2SpotterForecastCalculator.Estimate(
            input with { LocalCheckpoint = checkpoint }));
        Assert.Equal(FuelV2SpotterSource.LocalFuelCheckpoint, split.Source);
        Assert.Equal(2d, split.ExpectedLaps, 6);
        Assert.Equal(FuelV2SpotterSignal.WindowOpen, split.Signal);
        Assert.Equal(historical, FuelV2SpotterForecastCalculator.Estimate(
            input with { LocalCheckpoint = checkpoint with { RaceId = "old-race" } }));
        Assert.Equal(historical, FuelV2SpotterForecastCalculator.Estimate(
            input with { LocalCheckpoint = checkpoint with { EntryId = "car-b" } }));
        Assert.Null(FuelV2SpotterForecastCalculator.Estimate(input with { History = [] }));
        Assert.Null(FuelV2SpotterForecastCalculator.Estimate(input with { ContinuousProgress = false }));
    }

    [Fact]
    public void SpotterObservations_AmbiguousStopCannotConfirmARefuel()
    {
        var input = new FuelV2SpotterInputs("race-a", "car-a", new(13d, 0d), 80d, true, false, true,
            Enumerable.Repeat(new FuelV2SpotterHistorySample(3d, 1d, 75d, 72d, 3d, 25d, 25d), 6).ToArray(),
            [new("race-a", "car-a", new(12d, 0d), 100d)],
            new("race-a", "car-a", new(4d, 0d), 26d, [3d, 3d, 3d]));
        var outcome = Assert.IsType<FuelV2SpotterForecast>(FuelV2SpotterForecastCalculator.Estimate(input));
        Assert.Equal(FuelV2SpotterSource.ObservedPitVisit, outcome.Source);
        Assert.Equal(0d, outcome.LowerLaps);
        Assert.Equal(FuelV2SpotterSignal.Provisional, outcome.Signal);
    }

    [Fact]
    public void SpotterReusesRepeatedComparableVisitsWithoutTreatingThemAsFuelReadings()
    {
        var history = Enumerable.Repeat(new FuelV2SpotterHistorySample(3d, 1d, 75d, 72d, 3d, 25d, 25d), 6).ToArray();
        var visits = new[] { 22d, 44d, 66d, 88d }
            .Select(lap => new FuelV2SpotterPitVisit("race-a", "car-a", new(lap, 0d), 49d)).ToArray();
        var input = new FuelV2SpotterInputs("race-a", "car-a", new(105d, 0d), 80d, true, false, true, history, visits);
        var forecast = Assert.IsType<FuelV2SpotterForecast>(FuelV2SpotterForecastCalculator.Estimate(input));
        Assert.Equal(22d, forecast.RoutineCadenceLaps);
        Assert.Equal(5.5d, forecast.ExpectedLaps, 6);
        Assert.Equal(0d, forecast.LowerLaps);
        Assert.Equal(FuelV2SpotterSignal.Provisional, forecast.Signal);
    }

    [Fact]
    public void FillTarget_SizesGridAndEachVerifiedLegAgainstReserveCapacityAndDelivery()
    {
        var grid = new FuelV2FillTargetInputs(0d, 72d, 18d, 3.1d, 2d, 0d, true);
        Assert.Equal(57.8d, FuelV2FillTargetCalculator.Estimate(grid)!.RequestedAddLiters, 6);
        var stop = grid with { ArrivalFuelLiters = 6d, MaximumDistanceLaps = 10d, MaximumUnderdeliveryLiters = 1.3d };
        Assert.Equal(28.3d, FuelV2FillTargetCalculator.Estimate(stop)!.RequestedAddLiters, 6);
        Assert.Null(FuelV2FillTargetCalculator.Estimate(stop with { HorizonQualified = false }));
        Assert.Null(FuelV2FillTargetCalculator.Estimate(stop with { MaximumDistanceLaps = 23d }));
        Assert.Equal(0d, FuelV2FillTargetCalculator.Estimate(stop with { ArrivalFuelLiters = 40d })!.RequestedAddLiters);
    }

    [Fact]
    public void ExportSpotterAndFillBenchmarks()
    {
        var directory = Environment.GetEnvironmentVariable("TMR_FUEL_OBSERVER_BENCHMARK_DIRECTORY");
        if (!string.IsNullOrEmpty(directory))
        {
            Export<FuelV2SpotterInputs, FuelV2SpotterForecast>(directory, "spotter", FuelV2SpotterForecastCalculator.Estimate);
            Export<FuelV2FillTargetInputs, FuelV2FillTarget>(directory, "fill", FuelV2FillTargetCalculator.Estimate);
        }
    }

    [Fact]
    public void ExportCompetitorBenchmarks()
    {
        var directory = Environment.GetEnvironmentVariable("TMR_FUEL_COMPETITOR_BENCHMARK_DIRECTORY");
        if (!string.IsNullOrEmpty(directory))
        {
            Export<FuelV2SpotterInputs, FuelV2SpotterForecast>(directory, "opponent", FuelV2SpotterForecastCalculator.Estimate);
        }
    }

    private static void Export<TInput, TResult>(string directory, string suite, Func<TInput, TResult?> estimate)
        where TResult : class
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var results = File.ReadLines(Path.Combine(directory, suite + "-observations.jsonl")).Select(line =>
        {
            var row = JsonSerializer.Deserialize<Observation<TInput>>(line, options)!;
            return JsonSerializer.Serialize(new { row.Id, forecast = estimate(row.Input) }, options);
        });
        File.WriteAllLines(Path.Combine(directory, suite + "-v2.jsonl"), results);
    }

    private sealed record Observation<TInput>(string Id, TInput Input);
}
