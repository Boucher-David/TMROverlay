using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.PitService;
using Xunit;

namespace TmrOverlay.Core.Tests.Fuel.V2;

public sealed class FuelV2FinishStrategyCalculatorTests
{
    [Fact]
    public void SaveCanWinBySkippingAReachableStopWhenReserveClearsTheUpperBound()
    {
        var result = FuelV2FinishStrategyCalculator.Compare(Inputs());
        Assert.Equal(FuelV2FinishStrategyCall.Save, result.Call);
        Assert.True(result.NormalFuel?.StopRequired);
        Assert.False(result.SavingFuel?.StopRequired);
        Assert.True(result.LowerDeltaSeconds > 1d);
    }

    [Fact]
    public void PlausibleExtraLapDisallowsDeletingTheStop()
    {
        var result = FuelV2FinishStrategyCalculator.Compare(Inputs() with { UpperDistance = 21d });
        Assert.NotEqual(FuelV2FinishStrategyCall.Save, result.Call);
        Assert.True(result.SavingFuel?.StopRequired);
        Assert.True(result.SavingFuel?.PlannedUpperAddLiters > 0d);
    }

    [Fact]
    public void UnreachablePlannedPitCannotBeRescuedByAQuickRefuel()
    {
        var result = FuelV2FinishStrategyCalculator.Compare(Inputs() with
        {
            PitDistance = 19.5d, CurrentFuelLiters = 54d
        });
        Assert.Equal(FuelV2FinishStrategyCall.Hold, result.Call);
        Assert.Null(result.NormalFuel);
        Assert.Contains("infeasible", result.Reason);
    }

    [Fact]
    public void AFeasibleExitTargetMustFitTheEffectiveTank()
    {
        var result = FuelV2FinishStrategyCalculator.Compare(Inputs() with
        {
            PitDistance = 1d, CapacityLiters = 50d, CurrentFuelLiters = 35d
        });
        Assert.Equal(FuelV2FinishStrategyCall.Hold, result.Call);
        Assert.Null(result.NormalFuel);
    }

    [Fact]
    public void ProvisionalFinishRetainsThePointComparisonAndHoldsTheCall()
    {
        var result = FuelV2FinishStrategyCalculator.Compare(Inputs() with { FinishAndCapacityQualified = false });
        Assert.Equal(FuelV2FinishStrategyCall.Hold, result.Call);
        Assert.NotNull(result.ExpectedDeltaSeconds);
        Assert.Null(result.NormalFuel);
        Assert.Null(result.SavingFuel);
    }

    [Fact]
    public void UnqualifiedPitTimingHoldsARecommendationThatDependsOnIt()
    {
        var input = Inputs();
        var result = FuelV2FinishStrategyCalculator.Compare(input with
        {
            Service = input.Service with { ApplicabilityQualified = false }
        });
        Assert.Equal(FuelV2FinishStrategyCall.Hold, result.Call);
        Assert.Equal("pit timing incomplete", result.Reason);
    }

    [Fact]
    public void UnknownOverlapHoldsWhenSequentialAndParallelFavorDifferentPlans()
    {
        var input = Inputs() with
        {
            CurrentFuelLiters = 51d, PairedPaceLossSeconds = [0.16d, 0.16d, 0.16d],
        };
        var timing = input.Service with
        {
            TiresRequired = true, PumpLitersPerSecond = [0.8d, 0.8d, 0.8d],
            TireSeconds = [20d, 20d, 20d]
        };
        var sequential = FuelV2FinishStrategyCalculator.Compare(input with { Service = timing });
        var parallel = FuelV2FinishStrategyCalculator.Compare(input with
        {
            Service = timing with { ExecutionMode = PitServiceExecutionMode.Parallel }
        });
        var unknown = FuelV2FinishStrategyCalculator.Compare(input with
        {
            Service = timing with { ExecutionMode = PitServiceExecutionMode.Unknown }
        });
        Assert.True(sequential.ExpectedDeltaSeconds > 0d);
        Assert.True(parallel.ExpectedDeltaSeconds < 0d);
        Assert.Equal(FuelV2FinishStrategyCall.Hold, unknown.Call);
        Assert.True(unknown.LowerDeltaSeconds < 0d);
        Assert.True(unknown.UpperDeltaSeconds > 0d);
    }

    [Fact]
    public void ChangedBurnCanRequireAStopEvenWhenOldSavingLapsWouldDeleteIt()
    {
        var input = Inputs() with
        {
            ConditionBurn = new(4d, [3.15d, 3.16d, 3.17d], [2.96d, 2.97d, 2.98d])
        };
        var result = FuelV2FinishStrategyCalculator.Compare(input);
        Assert.True(result.SavingFuel?.StopRequired);
        Assert.True(result.SavingFuel?.PlannedUpperAddLiters > 0d);

        var provisional = FuelV2FinishStrategyCalculator.Compare(input with
        {
            ConditionBurn = input.ConditionBurn with { RecentSavingBurn = [3d] }
        });
        Assert.Equal(FuelV2FinishStrategyCall.Hold, provisional.Call);
        Assert.Null(provisional.SavingFuel);
    }

    [Fact]
    public void MatchedPaceIgnoresContaminatedSamplesAndDoesNotUseSparsePairs()
    {
        var pairs = Enumerable.Repeat(new FuelV2MatchedPaceLap(3d, 2.7d, .3d, true), 5)
            .Append(new FuelV2MatchedPaceLap(2d, .5d, 10d, false)).ToArray();
        var input = Inputs() with
        {
            NormalBurnSamples = [4d],
            SavingBurnSamples = [1d],
            PairedPaceLossSeconds = [50d],
            MatchedPaceLaps = pairs
        };
        var qualified = FuelV2FinishStrategyCalculator.Compare(input);
        Assert.Equal(FuelV2FinishStrategyCall.Save, qualified.Call);
        var sparse = FuelV2FinishStrategyCalculator.Compare(input with { MatchedPaceLaps = pairs.Skip(1).ToArray() });
        Assert.Equal(FuelV2FinishStrategyCall.Hold, sparse.Call);
    }

    [Fact]
    public void MeasuredMixedServiceReservesRoomForUnderDelivery()
    {
        var input = Inputs();
        var legacy = FuelV2FinishStrategyCalculator.Compare(input with
        {
            Service = input.Service with { TiresRequired = true, TireSeconds = [18d, 18d, 18d] }
        });
        var matched = FuelV2FinishStrategyCalculator.Compare(input with
        {
            Service = input.Service with
            {
                TiresRequired = true,
                MatchedStops = Enumerable.Repeat(new FuelV2MatchedPitStop(1.5d, 18d, 25d, .55d, 1.2d, 1d, true),
                    3).ToArray()
            }
        });
        Assert.Equal(1.2d, matched.NormalFuel!.PlannedUpperAddLiters - legacy.NormalFuel!.PlannedUpperAddLiters, 6);
        Assert.Equal(legacy.NormalFuel.ExitFuelTargetLiters, matched.NormalFuel.ExitFuelTargetLiters);
    }

    [Fact]
    public void TimedFinishPrefersAnExtraScoringCrossingOverEarlierElapsedFinish()
    {
        var input = Inputs() with
        {
            CurrentFuelLiters = 72d,
            PairedPaceLossSeconds = [.5d, .5d, .5d],
            UpperDistance = 21d,
            TimedFinish = new(1d, 2004d, 2005d, 2006d, 100d, 100d, 100d)
        };
        var result = FuelV2FinishStrategyCalculator.Compare(input);
        Assert.Equal(FuelV2FinishStrategyCall.Normal, result.Call);
        Assert.Equal(-1, result.ExpectedSavingCrossingDelta);
        Assert.Equal(-1, result.LowerSavingCrossingDelta);
        Assert.Equal(-1, result.UpperSavingCrossingDelta);
        Assert.Null(result.ExpectedDeltaSeconds);
        Assert.False(result.NormalFuel!.StopRequired);
    }

    private static FuelV2FinishStrategyInputs Inputs() => new(
        ExpectedDistance: 20d, LowerDistance: 20d, UpperDistance: 20d, PitDistance: 13d,
        CurrentFuelLiters: 59d, CapacityLiters: 80d, ReserveLiters: 2d,
        FinishAndCapacityQualified: true, NormalBurnSamples: [3d, 3d, 3d, 3d],
        SavingBurnSamples: [2.7d, 2.7d, 2.7d, 2.7d], PairedPaceLossSeconds: [0.3d, 0.30d, 0.31d],
        Service: new FuelV2FinishPitTiming(PitServiceExecutionMode.Sequential, true, false,
            [1.5d, 1.5d, 1.5d], [], [25d, 25d, 25d]));
}
