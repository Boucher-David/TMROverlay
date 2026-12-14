using System.Text.Json;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.PitService;
using Xunit;

namespace TmrOverlay.App.Tests.Fuel;

public sealed partial class FuelRaceForecastSweepTests
{
    [Fact]
    public void BlindForecastSeeds_ReplayedUnderFourRawRulesetLabels()
    {
        string[] rules = ["Default", "IMSA", "NEC", "DTM"];
        var rows = new List<string>();
        foreach (var rule in rules)
        {
            var scope = PitServiceRuleScopeCatalog.FromDCRuleSet(rule);
            Assert.Equal(rule, scope.RuleSetIdentity);
            Assert.False(scope.HasVerifiedExecutionMode);
            Assert.Equal(PitServiceExecutionMode.Unknown, scope.ExecutionMode);
            for (var index = 0; index < 512; index++)
            {
                var race = Generate(index * 17 % ScenarioCount);
                foreach (var withHistory in new[] { false, true })
                {
                    var baseline = Predict(race, withHistory);
                    var variant = Predict(race, withHistory, dcRuleSet: rule);
                    Assert.Equal(baseline.V2LapBudget.PrimaryLapsRemaining, variant.V2LapBudget.PrimaryLapsRemaining);
                    Assert.Equal(baseline.V2Burn, variant.V2Burn);
                    Assert.Equal(baseline.V2CanDriveAdvice, variant.V2CanDriveAdvice);
                    rows.Add(JsonSerializer.Serialize(new
                    {
                        id = $"race-{index:D3}-{(withHistory ? "history" : "empty")}",
                        rule,
                        crossings = variant.V2LapBudget.PrimaryLapsRemaining,
                        fuelLiters = variant.V2Burn,
                        canAdvise = variant.V2CanDriveAdvice
                    }));
                }
            }
        }

        Assert.Equal(4096, rows.Count);
        WriteRulesetRows("rule-raw-forecasts.jsonl", rows);
    }

    [Fact]
    public void ModeledServiceEvidence_EvaluatesStagedV2AgainstBlindInputs()
    {
        var directory = Environment.GetEnvironmentVariable("TMR_FUEL_RULESET_BENCHMARK_DIRECTORY");
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var rows = File.ReadLines(Path.Combine(directory, "service-observations.jsonl"))
            .Select(row => JsonSerializer.Deserialize<ServiceObservation>(row, options)!)
            .Select(observation => JsonSerializer.Serialize(EstimateStrategy(observation)))
            .ToArray();
        Assert.True(rows.Length > 0);
        WriteRulesetRows("service-v2.jsonl", rows);
    }

    private static object EstimateStrategy(ServiceObservation o)
    {
        var execution = o.ExecutionMode switch
        {
            "sequential" => PitServiceExecutionMode.Sequential,
            "concurrent" => PitServiceExecutionMode.Parallel,
            _ => PitServiceExecutionMode.Unknown
        };
        var timing = new FuelV2FinishPitTiming(execution, true, o.TireStopRequired, o.PumpRateSamples,
            o.TireTimeSamples, o.PitLaneSamples) { MatchedStops = o.MatchedStops ?? [] };
        var comparison = FuelV2FinishStrategyCalculator.Compare(new FuelV2FinishStrategyInputs(
            o.Laps, o.LowerDistance ?? o.Laps, o.UpperDistance ?? o.Laps, o.PitAfterLaps,
            o.FuelLiters, o.TankCapacityLiters, o.ReserveLiters, FinishAndCapacityQualified: o.EvidenceQualified ?? true, o.NormalBurnSamples, o.SaveBurnSamples, o.PaceLossSamples,
            timing)
        {
            ConditionBurn = o.ConditionBurn,
            MatchedPaceLaps = o.MatchedPaceLaps ?? [],
            TimedFinish = o.TimedFinish
        });
        return new
        {
            id = o.Id,
            deltaSeconds = comparison.ExpectedDeltaSeconds,
            call = comparison.Call.ToString().ToLowerInvariant(),
            estimatedNormalLiters = comparison.NormalFuel?.PlannedUpperAddLiters,
            estimatedSaveLiters = comparison.SavingFuel?.PlannedUpperAddLiters,
            comparison.LowerDeltaSeconds,
            comparison.UpperDeltaSeconds,
            comparison.ExpectedSavingCrossingDelta,
            comparison.LowerSavingCrossingDelta,
            comparison.UpperSavingCrossingDelta,
            reason = comparison.Reason
        };
    }

    private static void WriteRulesetRows(string name, IEnumerable<string> rows)
    {
        var directory = Environment.GetEnvironmentVariable("TMR_FUEL_RULESET_BENCHMARK_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            File.WriteAllLines(Path.Combine(directory, name), rows);
        }
    }

    private sealed record ServiceObservation(
        string Id, int Laps, double FuelLiters, double ReserveLiters, double TankCapacityLiters, int PitAfterLaps,
        double[] NormalBurnSamples, double[] SaveBurnSamples, double[] PaceLossSamples, double[] PumpRateSamples,
        double[] TireTimeSamples, double[] PitLaneSamples, bool TireStopRequired, string ExecutionMode,
        double? LowerDistance = null, double? UpperDistance = null, bool? EvidenceQualified = null,
        FuelV2FinishConditionEvidence? ConditionBurn = null, FuelV2MatchedPaceLap[]? MatchedPaceLaps = null,
        FuelV2MatchedPitStop[]? MatchedStops = null, FuelV2TimedFinishEvidence? TimedFinish = null);
}
