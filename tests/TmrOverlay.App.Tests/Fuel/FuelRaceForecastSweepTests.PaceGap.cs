using System.Globalization;
using System.Text.Json;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.Fuel;

public sealed partial class FuelRaceForecastSweepTests
{
    [Fact]
    public void OverallLeaderPaceGap_ChangesLocalDistanceAndFuelBudget()
    {
        var rows = new List<string>();
        int[] fixedDistances = [40, 100, 200, 500];
        int[] timedHours = [4, 6, 12, 24];
        (string Field, int Gap)[] fieldGaps =
        [
            ("same-class", 0), ("same-class", 2), ("same-class", 5), ("same-class", 10),
            ("GTP/GT3", 10), ("GTP/GT3", 15), ("GTP/GT3", 20)
        ];

        foreach (var (field, gap) in fieldGaps)
        foreach (var duration in fixedDistances.Select(laps => (Laps: laps, Hours: 0))
            .Concat(timedHours.Select(hours => (Laps: 0, Hours: hours))))
        for (var seed = 0; seed < 128; seed++)
        {
            var random = new Random(91845 + seed);
            var overallPace = seed == 0 ? 100d : 95d + random.NextDouble() * 10d;
            var localPace = overallPace + gap;
            var classPace = field == "GTP/GT3" ? localPace - 2d : overallPace;
            var localDelay = seed == 0 ? 0d : random.NextDouble() * 8d;
            var burn = seed == 0 ? 3d : 2.6d + random.NextDouble() * 0.8d;
            const double usableTank = 85d; // already excludes the reserve
            var fixedLaps = duration.Laps > 0 ? (int?)duration.Laps : null;
            var totalSeconds = duration.Hours > 0 ? duration.Hours * 3600d : (double?)null;
            var (flagAt, winnerLaps) = SimulateOverallFinish(overallPace, fixedLaps, totalSeconds);
            var localFinishLap = FirstLocalCrossingAtOrAfter(flagAt, localDelay, localPace);
            var localFinishesAt = localDelay + localFinishLap * localPace;
            Assert.InRange(localFinishLap, 1, winnerLaps);

            foreach (var checkpoint in new[] { 0d, 0.5d, 0.9d })
            {
                var elapsed = checkpoint * (totalSeconds ?? flagAt);
                var localProgress = Math.Max(0d, (elapsed - localDelay) / localPace);
                var overallProgress = elapsed / overallPace;
                var classProgress = elapsed / classPace;
                var lapsLeft = localFinishLap - (int)Math.Floor(localProgress + Epsilon);
                var trueFuel = (localFinishLap - localProgress) * burn;
                var (context, session) = PaceGapSession(fixedLaps, totalSeconds, elapsed);
                var options = new LiveRaceLapBudgetOptions(
                    StrategyPaceSeconds: localPace, StrategyPaceSource: "rolling strategy pace");
                var v2 = FuelV2LapBudgetStaging.Estimate(context, session, localProgress, overallProgress,
                    classProgress, overallPace, "rolling overall leader pace", options);
                var classOnly = FuelV2LapBudgetStaging.Estimate(context, session, localProgress, null,
                    classProgress, classPace, "rolling class leader pace", options);
                int? rawNominal = fixedLaps is { } nominal
                    ? FuelV2LapBudgetStaging.Estimate(context,
                        session with { SessionLapsRemain = nominal - (int)Math.Floor(overallProgress + Epsilon) },
                        localProgress, overallProgress, classProgress, overallPace, "rolling overall leader pace", options)
                        .PrimaryLapsRemaining
                    : null;
                Assert.NotNull(v2.PrimaryLapsRemaining);
                if (totalSeconds.HasValue)
                {
                    Assert.InRange(v2.PrimaryLapsRemaining.Value, lapsLeft, lapsLeft + 1);
                    Assert.False(classOnly.CanDriveFuelAdvice);
                }
                else if (checkpoint > 0d)
                {
                    Assert.Equal(lapsLeft, v2.PrimaryLapsRemaining);
                    Assert.Equal(lapsLeft, rawNominal);
                }

                var estimatedFuel = v2.ScoringDistance!.Value * burn;
                var noisyOverallPace = overallPace * (1d + 0.0075d * Math.Sin(seed + checkpoint));
                var noisyLocalPace = localPace * (1d + 0.0075d * Math.Cos(seed + checkpoint));
                var noisy = FuelV2LapBudgetStaging.Estimate(context, session, localProgress, overallProgress,
                    classProgress, noisyOverallPace, "rolling overall leader pace",
                    options with { StrategyPaceSeconds = noisyLocalPace });
                rows.Add(JsonSerializer.Serialize(new
                {
                    field, gap, seed, checkpoint,
                    distance = fixedLaps is { } count ? $"{count} laps" : $"{duration.Hours}h",
                    fixedLaps, hours = duration.Hours, winnerLaps, localFinishLap, flagAt, localFinishesAt,
                    overallPace, localPace, classPace, crossings = lapsLeft,
                    v2Crossings = v2.PrimaryLapsRemaining, classOnlyCrossings = classOnly.PrimaryLapsRemaining,
                    classOnlyCanAdvise = classOnly.CanDriveFuelAdvice,
                    nominalRemainingCrossings = rawNominal,
                    exactBurnPerLap = burn, trueFuel, estimatedFuel,
                    trueStopsFromFull = Math.Max(0d, Math.Ceiling(trueFuel / usableTank) - 1d),
                    v2StopsFromFull = Math.Max(0d, Math.Ceiling(estimatedFuel / usableTank) - 1d),
                    localProgress, overallProgress, classProgress,
                    remainingClock = session.SessionTimeRemainSeconds,
                    noisyOverallPace, noisyLocalPace, noisyV2Crossings = noisy.PrimaryLapsRemaining,
                    noisyV2Fuel = noisy.ScoringDistance * burn,
                    fuelFromCorrectCrossingsAtWholeLapBurn = lapsLeft * burn
                }));
            }
        }

        Assert.Equal(21_504, rows.Count);
        WriteRulesetRows("pace-gap-forecasts.jsonl", rows);
    }

    [Fact]
    public void MidRaceLeaderRetirement_ReforecastsAgainstReplacementLeader()
    {
        var rows = new List<string>();
        (string Field, double LocalGap, double ReplacementGap)[] changes =
        [
            ("same-class", 1d, 0.45d),
            .. (from local in new[] { 10d, 15d, 20d }
                from replacement in new[] { 2d, 5d, 8d }
                select ("GTP/GT3", local, replacement))
        ];
        (int Laps, int Hours)[] distances =
            [(40, 0), (100, 0), (200, 0), (500, 0), (0, 4), (0, 6), (0, 12), (0, 24)];
        foreach (var (field, localGap, replacementGap) in changes)
        foreach (var (laps, hours) in distances)
        for (var seed = 0; seed < 128; seed++)
        {
            var random = new Random(91845 + seed);
            var leaderPace = seed == 0 ? 100d : 95d + random.NextDouble() * 10d;
            var localPace = leaderPace + localGap;
            var replacementPace = leaderPace + replacementGap;
            var delay = seed == 0 ? 0d : random.NextDouble() * 8d;
            var burn = seed == 0 ? 3d : 2.6d + random.NextDouble() * 0.8d;
            int? fixedLaps = laps == 0 ? null : laps;
            double? totalSeconds = hours == 0 ? null : hours * 3600d;
            var (originalFlag, _) = SimulateOverallFinish(leaderPace, fixedLaps, totalSeconds);
            var (newFlag, _) = SimulateOverallFinish(replacementPace, fixedLaps, totalSeconds);
            var midpoint = (totalSeconds ?? originalFlag) / 2d;
            var localProgress = (midpoint - delay) / localPace;
            var localCompleted = (int)Math.Floor(localProgress + Epsilon);
            var classPace = field == "GTP/GT3" ? localPace - 2d : replacementPace;
            var firstPrediction = FirstLocalCrossingAtOrAfter(originalFlag, delay, localPace) - localCompleted;
            var updatedTruth = FirstLocalCrossingAtOrAfter(newFlag, delay, localPace) - localCompleted;
            var (context, session) = PaceGapSession(fixedLaps, totalSeconds, midpoint);
            var options = new LiveRaceLapBudgetOptions(
                StrategyPaceSeconds: localPace, StrategyPaceSource: "rolling strategy pace");
            var before = FuelV2LapBudgetStaging.Estimate(context, session, localProgress, midpoint / leaderPace,
                midpoint / classPace, leaderPace, "rolling overall leader pace", options);
            var after = FuelV2LapBudgetStaging.Estimate(context, session, localProgress, midpoint / replacementPace,
                midpoint / classPace, replacementPace, "rolling overall leader pace", options);
            Assert.Equal(firstPrediction, before.PrimaryLapsRemaining);
            Assert.Equal(updatedTruth, after.PrimaryLapsRemaining);

            var stale = FuelV2LapBudgetStaging.Estimate(context, session, localProgress, midpoint / replacementPace,
                midpoint / classPace, leaderPace, "rolling overall leader pace",
                options with { LeaderPaceProvisional = true });
            Assert.False(stale.CanDriveFuelAdvice);
            var distance = fixedLaps is { } count ? $"{count} laps" : $"{hours}h";
            rows.Add(JsonSerializer.Serialize(new
            {
                field, seed, distance, laps, hours, localGap, replacementGap, midpoint, originalFlag, newFlag,
                beforeCrossings = firstPrediction, afterCrossings = updatedTruth,
                v2Before = before.PrimaryLapsRemaining, v2After = after.PrimaryLapsRemaining,
                v2AfterStalePace = stale.PrimaryLapsRemaining, v2StaleCanAdvise = stale.CanDriveFuelAdvice,
                v2AfterFuel = after.ScoringDistance * burn,
                v2AfterStaleFuel = stale.ScoringDistance * burn,
                remainingClock = session.SessionTimeRemainSeconds,
                localProgress, replacementProgress = midpoint / replacementPace, classProgress = midpoint / classPace,
                leaderPace, localPace, replacementPace, classPace, burn,
                extraFuelLiters = (updatedTruth - firstPrediction) * burn
            }));
        }

        Assert.Equal(10_240, rows.Count);
        WriteRulesetRows("leader-retirement-forecasts.jsonl", rows);
    }

    [Fact]
    public void LeaderHandoff_RecordsWhenRollingPaceConvergesToTheReplacement()
    {
        const double handoffSeconds = 7200d;
        var rows = new List<string>();
        foreach (var replacementPace in new[] { 100.45d, 102d, 105d, 108d })
        {
            var tracker = new LiveRaceProjectionTracker();
            for (var crossing = 64; crossing <= 71; crossing++)
            {
                Observe(1, crossing - 0.02d, 100d);
                Observe(1, crossing + 0.02d, 100d);
            }

            var newProgress = handoffSeconds / replacementPace;
            Record(0, Observe(2, newProgress, replacementPace));
            var completed = (int)Math.Floor(newProgress);
            for (var crossing = 1; crossing <= 8; crossing++)
            {
                Observe(2, completed + crossing - 0.02d, replacementPace);
                Record(crossing, Observe(2, completed + crossing + 0.02d, replacementPace));
            }

            void Record(int newLaps, LiveRaceProjectionModel projection)
            {
                Assert.Equal(replacementPace, projection.OverallLeaderPaceSeconds);
                Assert.Equal(2, projection.OverallLeaderPaceCarIdx);
                Assert.Equal(newLaps < 3, projection.OverallLeaderPaceIsProvisional);
                rows.Add(JsonSerializer.Serialize(new
                {
                    replacementPace, newLaps, rollingPace = projection.OverallLeaderPaceSeconds,
                    projection.OverallLeaderPaceSampleCount, projection.OverallLeaderPaceIsProvisional
                }));
            }

            LiveRaceProjectionModel Observe(int car, double progress, double pace)
            {
                var elapsed = progress * pace;
                var lap = (int)Math.Floor(progress);
                var (context, session) = PaceGapSession(null, 14_400d, elapsed);
                var sample = new HistoricalTelemetrySample(
                    DateTimeOffset.UnixEpoch.AddSeconds(elapsed), elapsed, (int)(elapsed * 60), 1,
                    true, false, false, false, false, 40d, .4d, 60d, 45d,
                    lap + 1, lap, progress - lap, pace, pace, 20d, 25d, 1, false, 0,
                    SessionState: 4, LeaderCarIdx: car, LeaderLapCompleted: lap,
                    LeaderLapDistPct: progress - lap, LeaderLastLapTimeSeconds: pace,
                    LeaderBestLapTimeSeconds: pace);
                return tracker.Update(context, sample, LiveRaceModels.Empty with
                {
                    Session = session,
                    RaceProgress = LiveRaceProgressModel.Empty with { OverallLeaderProgressLaps = progress }
                });
            }
        }

        Assert.Equal(36, rows.Count);
        WriteRulesetRows("leader-rolling-pace-handoff.jsonl", rows);
    }

    [Fact]
    public void ScoringLeaderChange_UsesWarmSuccessorSamplesForEitherClass()
    {
        foreach (var wetness in new[] { 1, 4 })
        {
            const int handoff = 450;
            var tracker = new LiveRaceProjectionTracker();
            for (var elapsed = 0; elapsed < handoff; elapsed++)
            {
                ObserveLeader(tracker, elapsed, 1, 100d, 2, 108d, wetness);
            }

            var result = ObserveLeader(tracker, handoff, 2, 108d, 1, 100d, wetness);
            Assert.Equal(2, result.OverallLeaderPaceCarIdx);
            Assert.Equal(108d, result.OverallLeaderPaceSeconds!.Value, 2);
            Assert.True(result.OverallLeaderPaceSampleCount >= 3);
            Assert.False(result.OverallLeaderPaceIsProvisional);
        }
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(4, 1)]
    public void WetnessAndOverallLeaderChange_RequireNewConditionPace(int initialWetness, int newWetness)
    {
        const int handoff = 450;
        var tracker = new LiveRaceProjectionTracker();
        for (var elapsed = 0; elapsed < handoff; elapsed++)
        {
            var leader = initialWetness == 1 ? 1 : 2;
            ObserveLeader(tracker, elapsed, leader, 100d, 3 - leader, 108d, initialWetness);
        }

        var newLeader = newWetness == 1 ? 1 : 2;
        var first = ObserveLeader(tracker, handoff, newLeader, 108d, 3 - newLeader, 116d, newWetness);
        Assert.Equal(newLeader, first.OverallLeaderPaceCarIdx);
        Assert.Null(first.OverallLeaderPaceSeconds);
        Assert.True(first.OverallLeaderPaceIsProvisional);

        LiveRaceProjectionModel result = first;
        for (var elapsed = handoff + 1; elapsed <= handoff + 450; elapsed++)
        {
            result = ObserveLeader(tracker, elapsed, newLeader, 108d, 3 - newLeader, 116d, newWetness);
        }

        Assert.Equal(108d, result.OverallLeaderPaceSeconds);
        Assert.False(result.OverallLeaderPaceIsProvisional);
    }

    private static LiveRaceProjectionModel ObserveLeader(LiveRaceProjectionTracker tracker,
        int elapsed, int leader, double leaderPace, int follower, double followerPace, int wetness)
    {
        var (context, session) = PaceGapSession(null, 14_400d, elapsed);
        var leaderProgress = elapsed / leaderPace;
        var leaderLap = (int)Math.Floor(leaderProgress);
        var followerProgress = elapsed / followerPace;
        var followerLap = (int)Math.Floor(followerProgress);
        // Each car keeps its class as scoring order changes. The race model uses
        // the current leader's observed times in either grip context.
        var dry = wetness == 1;
        var sample = new HistoricalTelemetrySample(
            CapturedAtUtc: DateTimeOffset.UnixEpoch.AddSeconds(elapsed),
            SessionTime: elapsed, SessionTick: elapsed * 60, SessionInfoUpdate: 1,
            IsOnTrack: true, IsInGarage: false, OnPitRoad: false, PitstopActive: false,
            PlayerCarInPitStall: false, FuelLevelLiters: 40d, FuelLevelPercent: 0.4d,
            FuelUsePerHourKg: 60d, SpeedMetersPerSecond: 45d,
            Lap: leaderLap + 1, LapCompleted: leaderLap, LapDistPct: leaderProgress - leaderLap,
            LapLastLapTimeSeconds: leaderPace, LapBestLapTimeSeconds: leaderPace,
            AirTempC: 20d, TrackTempCrewC: 25d, TrackWetness: wetness, WeatherDeclaredWet: !dry,
            PlayerTireCompound: 0, SessionState: 4, LeaderCarIdx: leader, LeaderLapCompleted: leaderLap,
            LeaderLapDistPct: leaderProgress - leaderLap, LeaderLastLapTimeSeconds: leaderPace,
            LeaderBestLapTimeSeconds: leaderPace,
            AllCars: [
                new(leader, leaderLap, leaderProgress - leaderLap, null, null, 1, 1,
                    leader == 1 ? 100 : 200, 3, false),
                new(follower, followerLap, followerProgress - followerLap, null, null, 2, 1,
                    follower == 1 ? 100 : 200, 3, false)
            ]);
        return tracker.Update(context, sample, LiveRaceModels.Empty with
        {
            Session = session,
            RaceProgress = LiveRaceProgressModel.Empty with { OverallLeaderProgressLaps = leaderProgress }
        });
    }

    [Fact]
    public void FixedLapCheckered_LeavesOnlyLocalFractionUntilTheLocalLine()
    {
        var (context, session) = PaceGapSession(40, null, 4000d);
        var checkered = session with
        {
            SessionState = 5, TimedFinish = LiveTimedRaceFinish.LeaderCrossingObserved
        };
        var pending = FuelV2LapBudgetStaging.Estimate(context, checkered, 33.25d, 40d, 34d,
            100d, "rolling overall leader pace");
        var done = FuelV2LapBudgetStaging.Estimate(context,
            checkered with { TimedFinish = LiveTimedRaceFinish.LocalCrossingObserved }, 34.01d, 40d, 34d,
            100d, "rolling overall leader pace");
        Assert.Equal(1, pending.PrimaryLapsRemaining);
        Assert.Equal(0.75d, pending.ScoringDistance);
        Assert.False(pending.CanDriveFuelAdvice);
        Assert.Equal(0, done.PrimaryLapsRemaining);
        Assert.Equal(0d, done.ScoringDistance);
    }

    private static (HistoricalSessionContext Context, LiveSessionModel Session) PaceGapSession(
        int? fixedLaps, double? totalSeconds, double elapsed)
    {
        var session = LiveSessionModel.Empty with
        {
            SessionType = "Race", SessionState = 4, HasData = true,
            SessionTimeTotalSeconds = totalSeconds,
            SessionTimeRemainSeconds = totalSeconds - elapsed,
            SessionLapsTotal = fixedLaps
        };
        var empty = LiveTelemetrySnapshot.Empty.Context;
        var context = new HistoricalSessionContext
        {
            Car = empty.Car,
            Track = empty.Track,
            Conditions = empty.Conditions,
            Session = new HistoricalSessionIdentity
            {
                SessionType = "Race",
                SessionLaps = fixedLaps?.ToString(CultureInfo.InvariantCulture) ?? "unlimited",
                SessionTime = totalSeconds is { } seconds ? $"{seconds} sec" : null
            }
        };
        return (context, session);
    }

    private static (double Seconds, int Crossings) SimulateOverallFinish(
        double pace, int? fixedLaps, double? totalSeconds)
    {
        for (var lap = 1; ; lap++)
        {
            var now = lap * pace;
            if (lap == fixedLaps || (totalSeconds is { } clock && now + Epsilon >= clock))
            {
                return (now, lap);
            }
        }
    }

    private static int FirstLocalCrossingAtOrAfter(double flagAt, double delay, double pace)
    {
        for (var lap = 1; ; lap++)
        {
            if (delay + lap * pace + Epsilon >= flagAt)
            {
                return lap;
            }
        }
    }
}
