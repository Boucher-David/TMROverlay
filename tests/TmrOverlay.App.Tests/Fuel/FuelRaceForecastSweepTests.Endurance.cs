using System.Globalization;
using Xunit;

namespace TmrOverlay.App.Tests.Fuel;

public sealed partial class FuelRaceForecastSweepTests
{
    private const int EnduranceRacesPerDuration = 10_000;
    private const int EnduranceSeed = 9184327;
    private const int EnduranceSeedStride = 104729;
    private static readonly EnduranceHorizon[] EnduranceHorizons = Enum.GetValues<EnduranceHorizon>();
    private static readonly double[] EnduranceReservesLiters = [0.5d, 1d, 2d, 3d];
    private static readonly double[] EnduranceCapacityFactors = [0.62d, 0.80d, 0.93d, 1d];

    [Theory]
    [InlineData(4, 0)]
    [InlineData(6, 1)]
    [InlineData(12, 2)]
    [InlineData(24, 3)]
    public void EnduranceForecast_ScoresIndependentRacesAtDesignatedCheckpoints(int hours, int durationIndex)
    {
        var duration = hours * 3600;
        var groups = EnduranceHorizons.ToDictionary(
            horizon => horizon,
            _ => new List<EnduranceOutcome>(EnduranceRacesPerDuration));
        for (var index = 0; index < EnduranceRacesPerDuration; index++)
        {
            var raceId = durationIndex * EnduranceRacesPerDuration + index;
            var seed = (int)((EnduranceSeed + (long)raceId * EnduranceSeedStride) % int.MaxValue);
            var random = new Random(seed);
            var profile = Profiles[random.Next(3)];
            var reserve = EnduranceReservesLiters[random.Next(EnduranceReservesLiters.Length)];
            var cap = EnduranceCapacityFactors[random.Next(EnduranceCapacityFactors.Length)];
            var historyBurn = profile.HistoryLow + (profile.HistoryHigh - profile.HistoryLow) * random.NextDouble();
            var changedPace = random.Next(5) != 0;
            var slowStart = duration * (0.15d + random.NextDouble() * 0.68d);
            var slowEnd = slowStart + 150d + random.NextDouble() * 420d;
            var conditions = new EnduranceConditions(changedPace, slowStart, slowEnd,
                0.03d + random.NextDouble() * 0.05d, 0.8d + random.NextDouble() * 0.7d);
            var race = new Scenario(
                Index: raceId + ScenarioCount,
                Profile: profile,
                DurationSeconds: duration,
                FixedTotal: null,
                PublishedRemainingLaps: null,
                ClockRemaining: duration,
                LeaderProgress: 0d,
                LocalProgress: 0d,
                ObservedLeaderPace: profile.PaceSeconds,
                LocalPace: profile.PaceSeconds,
                BaseBurnLiters: profile.BurnLiters,
                AcceptedSamples: [],
                HistoryBurnLiters: historyBurn,
                Regime: BurnRegime.Steady,
                DriverCapacityFraction: cap,
                TankFuelLiters: 0d,
                ReserveLiters: reserve,
                HasExactPaceControl: false,
                FrameNearExpiryBoundary: false);

            var local = BuildEndurancePath(race, conditions, random);
            var opponent = BuildEndurancePath(race, conditions, random);
            var finish = ObserveTimedFinish(race,
                local.Skip(1).Select(lap => lap.Crossing),
                opponent.Skip(1).Select(lap => lap.Crossing));
            var final = local[finish.Crossings].Crossing;
            Assert.True(finish.Checkered!.ElapsedSeconds + Epsilon >= duration, race.Label);
            AssertNear(final.FuelUsedLiters, finish.BurnLiters, race);

            var early = duration * (0.12d + random.NextDouble() * 0.14d);
            var middle = duration * (0.44d + random.NextDouble() * 0.17d);
            var late = duration - profile.PaceSeconds * (3d + random.NextDouble() * 7d);
            foreach (var horizon in EnduranceHorizons)
            {
                var seconds = horizon switch
                {
                    EnduranceHorizon.FullRace => 0d,
                    EnduranceHorizon.EarlyFragment => early,
                    EnduranceHorizon.MiddleFragment => middle,
                    _ => late
                };
                var observedLocal = ReadEndurancePosition(local, seconds);
                var observedOpponent = ReadEndurancePosition(opponent, seconds);
                var localLeads = observedLocal.ProgressLaps > observedOpponent.ProgressLaps;
                var leaderPath = localLeads ? local : opponent;
                var observedLeader = localLeads ? observedLocal : observedOpponent;
                var pace = PaceAt(leaderPath, observedLeader.CompletedLaps, profile.PaceSeconds);
                var samples = CleanBurnAt(local, observedLocal.CompletedLaps, random);
                var tank = EnduranceTank(race, horizon, duration - seconds, random);
                var checkpoint = race with
                {
                    ClockRemaining = duration - seconds,
                    LeaderProgress = observedLeader.ProgressLaps,
                    LocalProgress = observedLocal.ProgressLaps,
                    ObservedLeaderPace = pace.ObservedSeconds,
                    LocalPace = localLeads ? pace.ObservedSeconds : PaceAt(local, observedLocal.CompletedLaps, profile.PaceSeconds).ObservedSeconds,
                    AcceptedSamples = samples,
                    TankFuelLiters = tank,
                    Regime = leaderPath[observedLeader.CompletedLaps].ReducedPace
                        ? BurnRegime.Restart
                        : BurnRegime.Steady
                };
                var truth = new Observation(
                    final.CompletedLaps - observedLocal.CompletedLaps,
                    final.CompletedLaps - observedLocal.ProgressLaps,
                    final.FuelUsedLiters - observedLocal.CumulativeBurnLiters);
                Assert.True(truth.Crossings > 0 && truth.BurnLiters > 0d, checkpoint.Label);

                var withoutHistory = Predict(checkpoint, includeExactHistory: false, pace: pace);
                var exactHistory = Predict(checkpoint, includeExactHistory: true, pace: pace);
                Assert.Equal(withoutHistory.V2LapBudget.PrimaryLapsRemaining, exactHistory.V2LapBudget.PrimaryLapsRemaining);
                AssertNear(checkpoint.EffectiveCapacityLiters, exactHistory.EffectiveCapacityLiters, checkpoint);
                groups[horizon].Add(new EnduranceOutcome(checkpoint, truth, withoutHistory, exactHistory, pace));
            }
        }

        var lateCases = groups[EnduranceHorizon.LateFragment];
        Assert.True(lateCases.Count(row => FuelShort(row, row.Truth.BurnLiters)) >= 1000);
        Assert.True(lateCases.Count(row => row.Frame.TankFuelLiters - row.Truth.BurnLiters - row.Frame.ReserveLiters >= 4d) >= 1000);
        output.WriteLine($"{hours}h: {EnduranceRacesPerDuration:N0} distinct race seeds, one checkpoint per race per horizon. "
            + "Both history modes share the same trajectory and tank input.");
        output.WriteLine("Two-car paths from green through checkered, with driver changes, variable pace and burn, and slower intervals. "
            + "Tank inputs are plausible independent snapshots. Integrated fuel demand assumes continued driving and excludes pit stops.");
        output.WriteLine("Wilson 95% intervals describe these artificial fixture populations by horizon. "
            + "Checkpoints from the same race are correlated and are never pooled into one interval.");
        foreach (var horizon in EnduranceHorizons)
        {
            var rows = groups[horizon];
            Assert.Equal(EnduranceRacesPerDuration, rows.Count);
            ReportEnduranceHorizon(horizon, rows);
            ExportEnduranceBlindCases(hours, horizon, rows);
        }
    }

    private static List<EnduranceLap> BuildEndurancePath(Scenario race, EnduranceConditions conditions, Random random)
    {
        var pace = race.Profile.PaceSeconds * (0.97d + 0.06d * random.NextDouble());
        var burn = race.Profile.BurnLiters * (0.94d + 0.12d * random.NextDouble());
        var driverStintSeconds = conditions.DriverHours * 3600d;
        double[] driverOffsets = [0d, 0.035d - 0.07d * random.NextDouble(), 0.025d - 0.05d * random.NextDouble()];
        var path = new List<EnduranceLap>((int)(race.DurationSeconds / pace * 1.15d) + 12)
        {
            new(new FinishLineCrossing(0, 0d, 0d), ReducedPace: false)
        };
        double elapsed = 0d;
        double cumulativeBurn = 0d;
        while (elapsed < race.DurationSeconds + 4d * pace)
        {
            var driver = (int)(elapsed / driverStintSeconds) % driverOffsets.Length;
            var paceChange = conditions.ChangesPace
                ? driverOffsets[driver] + conditions.Drift * Math.Sin(elapsed / race.DurationSeconds * (3d * Math.PI))
                : 0d;
            var reducedPace = conditions.ChangesPace && elapsed >= conditions.SlowStartSeconds && elapsed < conditions.SlowEndSeconds;
            var lapNoise = 0.015d * (2d * random.NextDouble() - 1d);
            var paceMultiplier = 1d + paceChange + lapNoise + (reducedPace ? 0.27d : 0d);
            var burnMultiplier = 1d - 1.15d * paceChange - 0.9d * lapNoise - (reducedPace ? 0.22d : 0d);
            elapsed += pace * paceMultiplier;
            cumulativeBurn += burn * burnMultiplier;
            path.Add(new EnduranceLap(new FinishLineCrossing(path.Count, elapsed, cumulativeBurn), reducedPace));
        }

        return path;
    }

    private static EndurancePosition ReadEndurancePosition(IReadOnlyList<EnduranceLap> path, double seconds)
    {
        var prior = 0;
        var next = path.Count - 1;
        while (prior + 1 < next)
        {
            var mid = prior + (next - prior) / 2;
            if (path[mid].Crossing.ElapsedSeconds <= seconds)
            {
                prior = mid;
            }
            else
            {
                next = mid;
            }
        }

        var before = path[prior].Crossing;
        var after = path[next].Crossing;
        var fraction = (seconds - before.ElapsedSeconds) / (after.ElapsedSeconds - before.ElapsedSeconds);
        return new EndurancePosition(
            before.CompletedLaps,
            before.CompletedLaps + fraction,
            before.FuelUsedLiters + (after.FuelUsedLiters - before.FuelUsedLiters) * fraction);
    }

    private static ForecastPaceEvidence PaceAt(IReadOnlyList<EnduranceLap> path, int completed, double nominalPace)
    {
        if (completed == 0)
        {
            return new ForecastPaceEvidence(nominalPace, null, "driver estimate");
        }

        var recent = Math.Min(5, completed);
        var rolling = (path[completed].Crossing.ElapsedSeconds - path[completed - recent].Crossing.ElapsedSeconds) / recent;
        var eligibleElapsed = 0d;
        var eligibleCount = 0;
        for (var lap = completed; lap > 0 && eligibleCount < 5; lap--)
        {
            if (!path[lap].ReducedPace)
            {
                eligibleElapsed += path[lap].Crossing.ElapsedSeconds - path[lap - 1].Crossing.ElapsedSeconds;
                eligibleCount++;
            }
        }

        var cleanPace = eligibleCount > 0 ? eligibleElapsed / eligibleCount : (double?)null;
        return new ForecastPaceEvidence(rolling, cleanPace, "rolling overall leader pace");
    }

    private static double[] CleanBurnAt(IReadOnlyList<EnduranceLap> path, int completed, Random random)
    {
        var wanted = random.Next(10) switch
        {
            0 => 0,
            1 => 1,
            2 => 4,
            3 => 5,
            4 => 9,
            _ => 10
        };
        var accepted = new List<double>(wanted);
        for (var lap = completed; lap > 0 && accepted.Count < wanted; lap--)
        {
            if (!path[lap].ReducedPace)
            {
                accepted.Add(path[lap].Crossing.FuelUsedLiters - path[lap - 1].Crossing.FuelUsedLiters);
            }
        }

        accepted.Reverse();
        return accepted.ToArray();
    }

    private static double EnduranceTank(Scenario race, EnduranceHorizon horizon, double clockRemaining, Random random)
    {
        if (horizon == EnduranceHorizon.FullRace)
        {
            return race.EffectiveCapacityLiters * (0.80d + random.NextDouble() * 0.20d);
        }

        if (horizon != EnduranceHorizon.LateFragment)
        {
            return race.EffectiveCapacityLiters * (0.15d + random.NextDouble() * 0.80d);
        }

        // A spread around a rough setup estimate gives comfortable, marginal
        // and short tanks without using the realized finish or its fuel burn.
        var roughNeed = (clockRemaining / race.Profile.PaceSeconds + 0.65d) * race.Profile.BurnLiters + race.ReserveLiters;
        var margin = random.Next(4) switch
        {
            0 => -7d + random.NextDouble() * 4d,
            1 => -1.5d + random.NextDouble() * 3d,
            2 => 3d + random.NextDouble() * 9d,
            _ => 10d + random.NextDouble() * 15d
        };
        return Math.Clamp(roughNeed + margin, 0.02d, race.EffectiveCapacityLiters);
    }

    private void ReportEnduranceHorizon(EnduranceHorizon horizon, IReadOnlyList<EnduranceOutcome> rows)
    {
        var label = horizon switch
        {
            EnduranceHorizon.FullRace => "green, full horizon",
            EnduranceHorizon.EarlyFragment => "early, remaining fragment",
            EnduranceHorizon.MiddleFragment => "middle, remaining fragment",
            _ => "late, remaining fragment"
        };
        var remaining = rows.Select(row => row.Frame.ClockRemaining / 60d).Order().ToArray();
        var lapErrors = rows.Select(row => row.NoHistory.V2LapBudget.PrimaryLapsRemaining!.Value - row.Truth.Crossings).ToArray();
        var absoluteLaps = lapErrors.Select(error => (double)Math.Abs(error)).Order().ToArray();
        var timing = FormattableString.Invariant($"{label}: {remaining[0]:F1}–{remaining[^1]:F1} min to expiry");
        var exact = WilsonRate(lapErrors.Count(error => error == 0), rows.Count);
        var under = WilsonRate(lapErrors.Count(error => error < 0), rows.Count);
        output.WriteLine(FormattableString.Invariant(
            $"{timing}, V2 crossings exact {exact}, under {under}, p95 absolute {Percentile(absoluteLaps, 0.95d):F0}, worst under {Math.Min(0, lapErrors.Min())} laps"));
        foreach (var useHistory in new[] { false, true })
        {
            var historyLabel = useHistory ? "exact history" : "no history";
            ReportEnduranceFuel($"V1 {historyLabel}", rows, useHistory, version2: false);
            ReportEnduranceFuel($"V2 {historyLabel}", rows, useHistory, version2: true);
        }

        var comparable = rows.Where(row => row.NoHistory.V2Burn.HasValue && row.ExactHistory.V2Burn.HasValue).ToArray();
        var improved = comparable.Count(row =>
            Math.Abs(row.ExactHistory.V2Burn!.Value - row.Truth.BurnLiters)
            < Math.Abs(row.NoHistory.V2Burn!.Value - row.Truth.BurnLiters) - Epsilon);
        var worsened = comparable.Count(row =>
            Math.Abs(row.ExactHistory.V2Burn!.Value - row.Truth.BurnLiters)
            > Math.Abs(row.NoHistory.V2Burn!.Value - row.Truth.BurnLiters) + Epsilon);
        var newlyAvailable = rows.Count(row => !row.NoHistory.V2Burn.HasValue && row.ExactHistory.V2Burn.HasValue);
        output.WriteLine($"Paired V2 history changes: closer {WilsonRate(improved, comparable.Length)}, "
            + $"farther {WilsonRate(worsened, comparable.Length)}, newly available {newlyAvailable}/{rows.Count}.");

        if (horizon == EnduranceHorizon.LateFragment)
        {
            ReportLateEnduranceCohorts(rows);
        }
    }

    private void ReportLateEnduranceCohorts(IReadOnlyList<EnduranceOutcome> rows)
    {
        var sharedEligible = rows.Where(row => HasEligibleV2Forecast(row.NoHistory) && HasEligibleV2Forecast(row.ExactHistory)).ToArray();
        var newlyEligible = rows.Where(row => !HasEligibleV2Forecast(row.NoHistory) && HasEligibleV2Forecast(row.ExactHistory)).ToArray();
        ReportEnduranceFuel("V2 late eligible in both, no history", sharedEligible, useHistory: false, version2: true);
        ReportEnduranceFuel("V2 late eligible in both, exact history", sharedEligible, useHistory: true, version2: true);
        ReportEnduranceFuel("V2 late newly eligible with exact history", newlyEligible, useHistory: true, version2: true);

        ReportLateCrossingGap("less than one lap behind", rows.Where(row => GapToLeader(row) < 1d));
        ReportLateCrossingGap("one to less than three laps behind", rows.Where(row => GapToLeader(row) is >= 1d and < 3d));
        ReportLateCrossingGap("three or more laps behind", rows.Where(row => GapToLeader(row) >= 3d));

        var worst = rows.MaxBy(row => row.NoHistory.V2LapBudget.PrimaryLapsRemaining - row.Truth.Crossings)!;
        output.WriteLine(FormattableString.Invariant(
            $"Largest late V2 crossing overestimate: case {worst.Frame.Index}, {worst.Frame.Profile.Name}, {GapToLeader(worst):F2} laps behind, actual {worst.Truth.Crossings}, estimated {worst.NoHistory.V2LapBudget.PrimaryLapsRemaining}."));
    }

    private void ReportLateCrossingGap(string label, IEnumerable<EnduranceOutcome> rows)
    {
        var errors = rows.Select(row => row.NoHistory.V2LapBudget.PrimaryLapsRemaining!.Value - row.Truth.Crossings).ToArray();
        var absolute = errors.Select(error => (double)Math.Abs(error)).Order().ToArray();
        var percentile = absolute.Length > 0
            ? Percentile(absolute, 0.95d).ToString("F0", CultureInfo.InvariantCulture)
            : "n/a";
        output.WriteLine($"Late V2 crossings, {label}: over {WilsonRate(errors.Count(error => error > 0), errors.Length)}, p95 absolute {percentile} laps.");
    }

    private void ReportEnduranceFuel(string label, IReadOnlyList<EnduranceOutcome> rows, bool useHistory, bool version2)
    {
        var eligible = 0;
        var shortCount = 0;
        var coveredCount = 0;
        var comfortableCount = 0;
        var optimistic = 0;
        var unnecessary = 0;
        var unnecessaryWhenComfortable = 0;
        var errors = new List<double>(rows.Count);
        foreach (var row in rows)
        {
            var forecast = useHistory ? row.ExactHistory : row.NoHistory;
            var fuel = version2 ? forecast.V2Burn : forecast.V1Burn;
            if (fuel is not { } predicted)
            {
                continue;
            }

            errors.Add(predicted - row.Truth.BurnLiters);
            if (!(version2 ? forecast.V2CanDriveAdvice : forecast.V1CanDriveAdvice))
            {
                continue;
            }

            eligible++;
            var predictedShort = FuelShort(row, predicted);
            if (FuelShort(row, row.Truth.BurnLiters))
            {
                shortCount++;
                if (!predictedShort)
                {
                    optimistic++;
                }
            }
            else
            {
                coveredCount++;
                unnecessary += predictedShort ? 1 : 0;
                if (row.Frame.TankFuelLiters - row.Truth.BurnLiters - row.Frame.ReserveLiters >= 4d)
                {
                    comfortableCount++;
                    unnecessaryWhenComfortable += predictedShort ? 1 : 0;
                }
            }
        }

        var errorSummary = errors.Count == 0
            ? "p95 L / worst optimistic L unavailable"
            : FormattableString.Invariant(
                $"p95 absolute {Percentile(errors.Select(Math.Abs).Order().ToArray(), 0.95d):F2} L, worst optimism {Math.Min(0d, errors.Min()):F2} L");
        output.WriteLine($"{label}: available {errors.Count}/{rows.Count}, eligible {eligible}/{rows.Count}, {errorSummary}, "
            + $"false safe among short {WilsonRate(optimistic, shortCount)}, unnecessary stop among covered {WilsonRate(unnecessary, coveredCount)}, "
            + $"unnecessary stop with at least 4 L spare above reserve {WilsonRate(unnecessaryWhenComfortable, comfortableCount)}");
    }

    private static double GapToLeader(EnduranceOutcome row) => row.Frame.LeaderProgress - row.Frame.LocalProgress;

    private static bool FuelShort(EnduranceOutcome row, double requiredLiters) =>
        requiredLiters + row.Frame.ReserveLiters > row.Frame.TankFuelLiters + Epsilon;

    private static string WilsonRate(int count, int population)
    {
        if (population == 0)
        {
            return "0/0 (n/a)";
        }

        const double z = 1.959963984540054d;
        var proportion = (double)count / population;
        var weight = z * z / population;
        var center = (proportion + weight / 2d) / (1d + weight);
        var halfWidth = z * Math.Sqrt(proportion * (1d - proportion) / population + weight / (4d * population)) / (1d + weight);
        return string.Create(CultureInfo.InvariantCulture,
            $"{count}/{population} {proportion:P2} [{Math.Max(0d, center - halfWidth):P2}, {Math.Min(1d, center + halfWidth):P2}]");
    }

    private enum EnduranceHorizon { FullRace, EarlyFragment, MiddleFragment, LateFragment }
    private sealed record EnduranceConditions(bool ChangesPace, double SlowStartSeconds, double SlowEndSeconds, double Drift, double DriverHours);
    private readonly record struct EnduranceLap(FinishLineCrossing Crossing, bool ReducedPace);
    private readonly record struct EndurancePosition(int CompletedLaps, double ProgressLaps, double CumulativeBurnLiters);
    private sealed record EnduranceOutcome(Scenario Frame, Observation Truth, Forecast NoHistory, Forecast ExactHistory, ForecastPaceEvidence Pace);
}
