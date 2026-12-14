using System.Globalization;
using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal static partial class LiveRaceLapBudgetEstimator
{
    // A small planning envelope around observed green pace. The caller still
    // needs qualified pace before the envelope can support fuel advice.
    private const double PaceUncertainty = 0.0075d;

    internal static int? ScheduledFixedLapTotal(HistoricalSessionContext context, LiveSessionModel session)
    {
        if (ContainsUnlimited(context.Session.SessionLaps))
        {
            return null;
        }

        var liveTotal = ValidLapCount(session.SessionLapsTotal);
        return liveTotal ?? (int.TryParse(context.Session.SessionLaps, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var scheduledLaps) ? ValidLapCount(scheduledLaps) : null);
    }

    private static LiveRaceLapBudget EstimateFixedLocalFinish(
        int lapTotal, double? racePaceSeconds, string racePaceSource, double? strategyProgress,
        double? overallProgress, LiveRaceLapBudgetOptions options, List<LiveRaceLapBudgetStateFlag> flags)
    {
        var local = ValidProgress(strategyProgress);
        var leader = ValidProgress(overallProgress);
        var leaderPace = LiveRaceProgressProjector.ValidLapTime(racePaceSeconds);
        var localPace = LiveRaceProgressProjector.ValidLapTime(options.StrategyPaceSeconds);
        if (local is null)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.StrategyProgressMissing);
        }

        if (leader is null)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.LeaderProgressMissing);
        }

        if (localPace is null)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.StrategyPaceFallback);
        }

        if (local is not { } progress || leader is not { } overall
            || leaderPace is not { } leadSeconds || localPace is not { } localSeconds
            || overall >= lapTotal || progress >= lapTotal)
        {
            return Budget(WholeLapsRemaining(lapTotal, local), Remaining(lapTotal, local),
                lapTotal, LiveRaceLapBudgetSource.FixedLapTotal, LiveRaceLapBudgetConfidence.Low, flags, false);
        }

        var distance = FinishDistance(leadSeconds, localSeconds);
        var upperDistance = Math.Max(distance, FinishDistance(
            leadSeconds * (1d + PaceUncertainty), localSeconds * (1d - PaceUncertainty)));
        var confidence = TimedConfidence(racePaceSource, flags);
        var crossings = (int)Math.Ceiling(distance - CrossingTolerance);
        return Budget(crossings, distance, lapTotal, LiveRaceLapBudgetSource.FixedLocalFinishProjection,
            confidence, flags, confidence == LiveRaceLapBudgetConfidence.High,
            scoringLapsRemaining: distance) with
        {
            EstimatedLocalFinishLap = Math.Floor(progress) + crossings,
            ConservativeScoringLapsRemaining = upperDistance
        };

        double FinishDistance(double overallLapSeconds, double localLapSeconds)
        {
            var untilFlag = Math.Min((lapTotal - overall) * overallLapSeconds,
                (lapTotal - progress) * localLapSeconds);
            return Math.Min(lapTotal - progress,
                ScoringCrossings(LapPhase(progress), untilFlag, localLapSeconds) - LapPhase(progress));
        }
    }

    private static LiveRaceLapBudget FixedCheckeredPending(double? strategyProgress,
        LiveTimedRaceFinish finish, List<LiveRaceLapBudgetStateFlag> flags)
    {
        flags.Add(LiveRaceLapBudgetStateFlag.OwnCheckeredPending);
        var progress = ValidProgress(strategyProgress);
        var distance = finish == LiveTimedRaceFinish.LeaderCrossingObserved && progress is { } local
            ? 1d - LapPhase(local) : (double?)null;
        return Budget(distance.HasValue ? 1 : null, distance, null, LiveRaceLapBudgetSource.FixedCheckeredPending,
            LiveRaceLapBudgetConfidence.Low, flags, false, scoringLapsRemaining: distance);
    }

    private static double LatestTimedFlagSeconds(double clock, double leaderProgress, double leaderPace,
        double localProgress, double localPace)
    {
        var leaderSlow = leaderPace * (1d + PaceUncertainty);
        var localSlow = localPace * (1d + PaceUncertainty);
        var latestFlagLap = Math.Ceiling(Math.Max(
            leaderProgress + clock / (leaderPace * (1d - PaceUncertainty)),
            localProgress + clock / (localPace * (1d - PaceUncertainty))) - CrossingTolerance);
        return Math.Min(clock + Math.Max(leaderSlow, localSlow), Math.Max(clock,
            Math.Min((latestFlagLap - leaderProgress) * leaderSlow, (latestFlagLap - localProgress) * localSlow)));
    }

    private static double TimedFlagSeconds(double clock, double leaderProgress, double leaderPace,
        double localProgress, double localPace)
    {
        var frontAtExpiry = Math.Max(leaderProgress + clock / leaderPace, localProgress + clock / localPace);
        var flagLap = Math.Ceiling(frontAtExpiry - CrossingTolerance);
        return Math.Max(clock, Math.Min((flagLap - leaderProgress) * leaderPace,
            (flagLap - localProgress) * localPace));
    }
}
