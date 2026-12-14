using System.Globalization;
using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal static partial class LiveRaceLapBudgetEstimator
{
    private const int UnlimitedLapsSentinel = 32000;
    private const int MaxPlausibleLiveLapCount = 1000;
    private const double CrossingTolerance = 0.000001d;

    public static LiveRaceLapBudget Estimate(
        HistoricalSessionContext context,
        LiveSessionModel session,
        double? strategyCarProgressLaps,
        double? overallLeaderProgressLaps,
        double? classLeaderProgressLaps,
        double? racePaceSeconds,
        string racePaceSource,
        LiveRaceLapBudgetOptions? options = null)
    {
        options ??= LiveRaceLapBudgetOptions.None;
        var flags = InitialFlags(options);

        if (!IsRaceSession(context, session))
        {
            return Budget(null, null, null, LiveRaceLapBudgetSource.Unavailable, LiveRaceLapBudgetConfidence.Blocked, flags, false);
        }

        var fixedTotal = options.ProjectLocalFinish ? ScheduledFixedLapTotal(context, session) : null;
        var timedRace = fixedTotal is null && IsTimedRace(context, session);
        if (session.SessionState is >= 6
            || (!options.ProjectLocalFinish && !timedRace && session.SessionState is >= 5)
            || session.TimedFinish is LiveTimedRaceFinish.LocalCrossingObserved or LiveTimedRaceFinish.LocalCheckeredFlag)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.SessionFinished);
            return Budget(
                0,
                0d,
                overallLeaderProgressLaps ?? classLeaderProgressLaps ?? strategyCarProgressLaps,
                LiveRaceLapBudgetSource.TimedExpiredFinalLap,
                LiveRaceLapBudgetConfidence.Authoritative,
                flags,
                false);
        }

        if (timedRace && (session.SessionState == 5
            || (session.SessionState is null or 4 && session.SessionTimeRemainSeconds == 0d)))
        {
            return EstimatePendingTimedFinish(
                strategyCarProgressLaps, overallLeaderProgressLaps ?? classLeaderProgressLaps,
                racePaceSeconds, options, session.TimedFinish, flags);
        }

        if (options.ProjectLocalFinish && !timedRace
            && (session.SessionState is >= 5 || session.TimedFinish == LiveTimedRaceFinish.LeaderCrossingObserved))
        {
            return FixedCheckeredPending(strategyCarProgressLaps, session.TimedFinish, flags);
        }

        if (fixedTotal is { } scheduledLaps && session.SessionState is null or 4)
        {
            return EstimateFixedLocalFinish(scheduledLaps, racePaceSeconds, racePaceSource,
                strategyCarProgressLaps, overallLeaderProgressLaps, options, flags);
        }

        if (ValidLapCount(session.SessionLapsRemain) is { } liveLapsRemaining
            && (!options.ProjectLocalFinish || !timedRace))
        {
            var estimatedFinishLap = ValidLapCount(session.SessionLapsTotal) is { } publishedLapTotal
                ? publishedLapTotal
                : Add(strategyCarProgressLaps, liveLapsRemaining);
            return Budget(
                liveLapsRemaining,
                liveLapsRemaining,
                estimatedFinishLap,
                LiveRaceLapBudgetSource.PublishedLapsRemaining,
                options.ProjectLocalFinish ? LiveRaceLapBudgetConfidence.Low : LiveRaceLapBudgetConfidence.Authoritative,
                flags,
                !options.ProjectLocalFinish);
        }

        var timedOrUnlimited = IsTimedOrUnlimitedSession(context, session);
        if (!timedOrUnlimited && ValidLapCount(session.SessionLapsTotal) is { } liveLapTotal)
        {
            return Budget(
                WholeLapsRemaining(liveLapTotal, strategyCarProgressLaps),
                Remaining(liveLapTotal, strategyCarProgressLaps),
                liveLapTotal,
                LiveRaceLapBudgetSource.FixedLapTotal,
                options.ProjectLocalFinish ? LiveRaceLapBudgetConfidence.Low : LiveRaceLapBudgetConfidence.Authoritative,
                flags,
                !options.ProjectLocalFinish);
        }

        if (!IsRacePreGreen(context, session)
            && ValidPositive(session.SessionTimeRemainSeconds) is { } timeRemaining)
        {
            if (LiveRaceProgressProjector.ValidLapTime(racePaceSeconds) is { } racePace)
            {
                return EstimateTimedLiveClock(
                    timeRemaining,
                    racePace,
                    racePaceSource,
                    strategyCarProgressLaps,
                    overallLeaderProgressLaps,
                    classLeaderProgressLaps,
                    options,
                    flags);
            }

            if (options.PaceContaminated)
            {
                flags.Add(LiveRaceLapBudgetStateFlag.CleanPaceUnavailable);
                return Budget(null, null, null, LiveRaceLapBudgetSource.TimedWaitingForCleanPace,
                    LiveRaceLapBudgetConfidence.Blocked, flags, false);
            }
        }

        var scheduledSeconds = ParseSeconds(context.Session.SessionTime);
        if (scheduledSeconds is not null && LiveRaceProgressProjector.ValidLapTime(racePaceSeconds) is { } scheduledLapSeconds)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.PreGreen);
            flags.Add(LiveRaceLapBudgetStateFlag.PaceSeedOnly);
            var possibleLaps = scheduledSeconds.Value / scheduledLapSeconds;
            var estimatedLaps = (int)Math.Ceiling(possibleLaps);
            return Budget(
                estimatedLaps,
                possibleLaps,
                possibleLaps,
                LiveRaceLapBudgetSource.TimedPreGreenEstimate,
                LiveRaceLapBudgetConfidence.Low,
                flags,
                false);
        }

        flags.Add(IsRacePreGreen(context, session)
            ? LiveRaceLapBudgetStateFlag.PreGreen
            : LiveRaceLapBudgetStateFlag.ClockMissing);
        return Budget(
            null,
            null,
            null,
            IsRacePreGreen(context, session)
                ? LiveRaceLapBudgetSource.Unavailable
                : LiveRaceLapBudgetSource.MissingActiveClock,
            LiveRaceLapBudgetConfidence.Blocked,
            flags,
            false);
    }

    private static LiveRaceLapBudget EstimateTimedLiveClock(
        double timeRemaining,
        double racePace,
        string racePaceSource,
        double? strategyCarProgressLaps,
        double? overallLeaderProgressLaps,
        double? classLeaderProgressLaps,
        LiveRaceLapBudgetOptions options,
        List<LiveRaceLapBudgetStateFlag> flags)
    {
        var overallProgress = ValidProgress(overallLeaderProgressLaps);
        var leaderProgress = overallProgress ?? ValidProgress(classLeaderProgressLaps);
        strategyCarProgressLaps = ValidProgress(strategyCarProgressLaps);
        var strategyPace = LiveRaceProgressProjector.ValidLapTime(options.StrategyPaceSeconds);
        if (strategyPace is null || (options.StrategyPaceSource is { } strategyPaceSource && IsSeedPace(strategyPaceSource)))
        {
            flags.Add(LiveRaceLapBudgetStateFlag.StrategyPaceFallback);
        }

        if (overallProgress is null)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.LeaderProgressMissing);
        }

        if (leaderProgress is null)
        {
            if (strategyCarProgressLaps is null)
            {
                flags.Add(LiveRaceLapBudgetStateFlag.StrategyProgressMissing);
            }

            var noLeaderRemaining = timeRemaining / racePace + 1d;
            return Budget(
                (int)Math.Ceiling(noLeaderRemaining),
                noLeaderRemaining,
                null,
                LiveRaceLapBudgetSource.TimedLiveClock,
                LiveRaceLapBudgetConfidence.Low,
                flags,
                false);
        }

        var rawFinishLap = leaderProgress.Value + timeRemaining / racePace;
        var conservativeFinishLap = Math.Ceiling(rawFinishLap - CrossingTolerance);
        var protectiveFinishLap = ProtectiveFinishLap(leaderProgress.Value, timeRemaining, options);
        var usedProtectiveFinishLap = protectiveFinishLap is { } protective && protective > conservativeFinishLap;
        var progress = strategyCarProgressLaps ?? leaderProgress.Value;
        if (strategyCarProgressLaps is null)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.StrategyProgressMissing);
        }

        if (IsSeedPace(racePaceSource))
        {
            flags.Add(LiveRaceLapBudgetStateFlag.PaceSeedOnly);
        }

        if (IsNearLapBoundary(rawFinishLap))
        {
            flags.Add(LiveRaceLapBudgetStateFlag.BoundaryRisk);
        }

        var confidence = TimedConfidence(racePaceSource, flags);
        var phase = LapPhase(progress);
        var secondsToFlag = options.ProjectLocalFinish && strategyPace is { } localPace && overallProgress is not null
            ? TimedFlagSeconds(timeRemaining, leaderProgress.Value, racePace, progress, localPace)
            : Math.Max(timeRemaining, (conservativeFinishLap - leaderProgress.Value) * racePace);
        var crossings = ScoringCrossings(phase, secondsToFlag, strategyPace ?? racePace);
        if (usedProtectiveFinishLap)
        {
            var cleanPace = LiveRaceProgressProjector.ValidLapTime(options.CleanRacePaceSeconds) ?? racePace;
            var protectedSeconds = Math.Max(timeRemaining, (protectiveFinishLap!.Value - leaderProgress.Value) * cleanPace);
            crossings = Math.Max(crossings, ScoringCrossings(phase, protectedSeconds, strategyPace ?? cleanPace));
        }

        return Budget(
            crossings,
            timeRemaining / (strategyPace ?? racePace),
            rawFinishLap,
            usedProtectiveFinishLap
                ? LiveRaceLapBudgetSource.TimedLiveClockHeldCleanPace
                : LiveRaceLapBudgetSource.TimedLiveClock,
            confidence,
            flags,
            strategyCarProgressLaps is not null
                && confidence is LiveRaceLapBudgetConfidence.Authoritative or LiveRaceLapBudgetConfidence.High,
            projectionSource: LiveRaceLapBudgetSource.TimedLiveClock,
            scoringLapsRemaining: Math.Max(0d, crossings - phase)) with
        {
            EstimatedLocalFinishLap = strategyCarProgressLaps is not null ? Math.Floor(progress) + crossings : null,
            ConservativeScoringLapsRemaining = options.ProjectLocalFinish && strategyPace is { } horizonPace && overallProgress is not null
                ? Math.Max(crossings, ScoringCrossings(phase, LatestTimedFlagSeconds(timeRemaining,
                    leaderProgress.Value, racePace, progress, horizonPace),
                    horizonPace * (1d - PaceUncertainty))) - phase
                : null
        };
    }

    private static LiveRaceLapBudget EstimatePendingTimedFinish(
        double? strategyProgress, double? leaderProgress, double? racePaceSeconds,
        LiveRaceLapBudgetOptions options, LiveTimedRaceFinish finish, List<LiveRaceLapBudgetStateFlag> flags)
    {
        flags.Add(LiveRaceLapBudgetStateFlag.ClockExpired);
        flags.Add(LiveRaceLapBudgetStateFlag.OwnCheckeredPending);

        var progress = ValidProgress(strategyProgress);
        var leader = ValidProgress(leaderProgress);
        var phase = progress is { } local ? LapPhase(local) : 0d;
        int? crossings = null;
        if (progress is null)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.StrategyProgressMissing);
        }
        else if (finish == LiveTimedRaceFinish.LeaderCrossingObserved)
        {
            crossings = 1;
        }
        else if (leader is { } reference)
        {
            var leaderPace = LiveRaceProgressProjector.ValidLapTime(racePaceSeconds);
            var strategyPace = LiveRaceProgressProjector.ValidLapTime(options.StrategyPaceSeconds) ?? leaderPace;
            var estimatedLeaderFraction = 1d - LapPhase(reference);
            crossings = leaderPace is { } seconds && strategyPace is { } localPace
                ? ScoringCrossings(phase, estimatedLeaderFraction * seconds, localPace)
                : ScoringCrossings(phase, estimatedLeaderFraction, 1d);
        }
        else
        {
            flags.Add(LiveRaceLapBudgetStateFlag.LeaderProgressMissing);
            crossings = 2;
        }

        var scoringDistance = crossings - phase;
        return Budget(crossings, scoringDistance, null,
            LiveRaceLapBudgetSource.TimedExpiredFinalLap, LiveRaceLapBudgetConfidence.Low, flags, false,
            scoringLapsRemaining: scoringDistance);
    }

    private static int ScoringCrossings(double localPhase, double secondsToLeaderFinish, double localPace) =>
        Math.Max(1, (int)Math.Ceiling(localPhase + secondsToLeaderFinish / localPace - CrossingTolerance));

    private static double LapPhase(double progress) => progress - Math.Floor(progress);

    private static double? ValidProgress(double? value) =>
        value is { } progress and >= 0d && double.IsFinite(progress) ? progress : null;

    private static List<LiveRaceLapBudgetStateFlag> InitialFlags(LiveRaceLapBudgetOptions options)
    {
        var flags = new List<LiveRaceLapBudgetStateFlag>();
        if (options.PaceContaminated)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.PaceContaminated);
        }

        if (options.LeaderPaceProvisional)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.LeaderPaceProvisional);
        }

        if (options.FrontPackPaceDisagreement)
        {
            flags.Add(LiveRaceLapBudgetStateFlag.FrontPackPaceDisagreement);
        }

        return flags;
    }

    private static double? ProtectiveFinishLap(
        double leaderProgress,
        double timeRemaining,
        LiveRaceLapBudgetOptions options)
    {
        if (!options.PaceContaminated && !options.FrontPackPaceDisagreement)
        {
            return null;
        }

        var protectiveFinishLap = options.PreviousCleanEstimatedFinishLap;
        if (LiveRaceProgressProjector.ValidLapTime(options.CleanRacePaceSeconds) is { } cleanPace)
        {
            protectiveFinishLap = Math.Max(
                protectiveFinishLap ?? 0d,
                Math.Ceiling(leaderProgress + timeRemaining / cleanPace));
        }

        return protectiveFinishLap;
    }

    private static LiveRaceLapBudgetConfidence TimedConfidence(
        string racePaceSource,
        IReadOnlyCollection<LiveRaceLapBudgetStateFlag> flags)
    {
        if (flags.Contains(LiveRaceLapBudgetStateFlag.LeaderProgressMissing)
            || flags.Contains(LiveRaceLapBudgetStateFlag.StrategyProgressMissing))
        {
            return LiveRaceLapBudgetConfidence.Low;
        }

        if (flags.Contains(LiveRaceLapBudgetStateFlag.PaceContaminated)
            || flags.Contains(LiveRaceLapBudgetStateFlag.FrontPackPaceDisagreement)
            || flags.Contains(LiveRaceLapBudgetStateFlag.BoundaryRisk)
            || flags.Contains(LiveRaceLapBudgetStateFlag.LeaderPaceProvisional))
        {
            return LiveRaceLapBudgetConfidence.Medium;
        }

        if (racePaceSource.Contains("rolling", StringComparison.OrdinalIgnoreCase))
        {
            return LiveRaceLapBudgetConfidence.High;
        }

        return IsSeedPace(racePaceSource)
            ? LiveRaceLapBudgetConfidence.Low
            : LiveRaceLapBudgetConfidence.Medium;
    }

    private static LiveRaceLapBudget Budget(
        int? primaryLapsRemaining,
        double? possibleLapsRemaining,
        double? estimatedFinishLap,
        LiveRaceLapBudgetSource source,
        LiveRaceLapBudgetConfidence confidence,
        IEnumerable<LiveRaceLapBudgetStateFlag> flags,
        bool canDriveFuelAdvice,
        LiveRaceLapBudgetSource? projectionSource = null,
        double? scoringLapsRemaining = null)
    {
        int? wholeLaps = primaryLapsRemaining is { } laps && laps >= 0 ? laps : null;
        return new LiveRaceLapBudget(
            PrimaryLapsRemaining: wholeLaps,
            PossibleLapsRemaining: possibleLapsRemaining,
            EstimatedFinishLap: estimatedFinishLap,
            Source: source,
            ProjectionSource: projectionSource ?? source,
            Confidence: confidence,
            StateFlags: flags.Distinct().ToArray(),
            DisplayLabel: wholeLaps is { } displayLaps
                ? $"{displayLaps.ToString(CultureInfo.InvariantCulture)} {(displayLaps == 1 ? "lap" : "laps")}"
                : "laps unknown",
            CanDriveFuelAdvice: canDriveFuelAdvice && wholeLaps is not null)
        {
            ScoringLapsRemaining = scoringLapsRemaining ?? possibleLapsRemaining
        };
    }

    private static int? WholeLapsRemaining(double finishLap, double? progressLaps)
    {
        return progressLaps is { } progress
            ? (int)Math.Ceiling(Math.Max(0d, finishLap - progress))
            : (int)Math.Ceiling(Math.Max(0d, finishLap));
    }

    private static double? Remaining(double finishLap, double? progressLaps)
    {
        return progressLaps is { } progress
            ? Math.Max(0d, finishLap - progress)
            : finishLap;
    }

    private static double? Add(double? value, double amount)
    {
        return value is { } finite && IsFinite(finite)
            ? finite + amount
            : null;
    }

    private static bool IsNearLapBoundary(double rawFinishLap)
    {
        var nearest = Math.Round(rawFinishLap);
        return Math.Abs(rawFinishLap - nearest) <= 0.08d;
    }

    private static bool IsSeedPace(string source)
    {
        return source.Contains("estimate", StringComparison.OrdinalIgnoreCase)
            || source.Contains("scheduled", StringComparison.OrdinalIgnoreCase)
            || source.Contains("history", StringComparison.OrdinalIgnoreCase);
    }

    private static double? ParseSeconds(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Replace("sec", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? ValidPositive(seconds)
            : null;
    }

    private static bool IsTimedOrUnlimitedSession(HistoricalSessionContext context, LiveSessionModel session)
    {
        return ContainsUnlimited(context.Session.SessionLaps)
            || session.SessionLapsTotal is >= UnlimitedLapsSentinel
            || session.SessionLapsRemain is >= UnlimitedLapsSentinel;
    }

    internal static bool IsTimedRace(HistoricalSessionContext context, LiveSessionModel session) =>
        IsRaceSession(context, session)
        && (IsTimedOrUnlimitedSession(context, session)
            || (ValidLapCount(session.SessionLapsTotal) is null
                && ValidLapCount(session.SessionLapsRemain) is null
                && ParseSeconds(context.Session.SessionTime) is not null));

    private static bool IsRacePreGreen(HistoricalSessionContext context, LiveSessionModel session)
    {
        return session.SessionState is >= 1 and <= 3
            && IsRaceSession(context, session);
    }

    internal static bool IsRaceSession(HistoricalSessionContext context, LiveSessionModel session)
    {
        return ContainsRace(context.Session.SessionType)
            || ContainsRace(context.Session.SessionName)
            || ContainsRace(context.Session.EventType)
            || ContainsRace(session.SessionType)
            || ContainsRace(session.SessionName)
            || ContainsRace(session.EventType);
    }

    private static bool ContainsUnlimited(string? value)
    {
        return value?.IndexOf("unlimited", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool ContainsRace(string? value)
    {
        return value?.IndexOf("race", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static int? ValidLapCount(int? laps)
    {
        return laps is { } lapCount
            && lapCount > 0
            && lapCount < UnlimitedLapsSentinel
            && lapCount <= MaxPlausibleLiveLapCount
            ? lapCount
            : null;
    }

    private static double? ValidPositive(double? value)
    {
        return value is { } positiveValue && positiveValue > 0d && IsFinite(positiveValue)
            ? positiveValue
            : null;
    }

    private static bool IsFinite(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }
}

internal sealed record LiveRaceLapBudget(
    int? PrimaryLapsRemaining,
    double? PossibleLapsRemaining,
    double? EstimatedFinishLap,
    LiveRaceLapBudgetSource Source,
    LiveRaceLapBudgetSource ProjectionSource,
    LiveRaceLapBudgetConfidence Confidence,
    IReadOnlyList<LiveRaceLapBudgetStateFlag> StateFlags,
    string DisplayLabel,
    bool CanDriveFuelAdvice)
{
    public double? ScoringLapsRemaining { get; init; }
    public double? EstimatedLocalFinishLap { get; init; }
    public double? ConservativeScoringLapsRemaining { get; init; }
}

internal sealed record LiveRaceLapBudgetOptions(
    bool PaceContaminated = false,
    bool FrontPackPaceDisagreement = false,
    double? CleanRacePaceSeconds = null,
    string? CleanRacePaceSource = null,
    double? PreviousCleanEstimatedFinishLap = null,
    double? StrategyPaceSeconds = null,
    string? StrategyPaceSource = null,
    bool ProjectLocalFinish = false,
    bool LeaderPaceProvisional = false)
{
    public static LiveRaceLapBudgetOptions None { get; } = new();
}

internal enum LiveRaceLapBudgetSource
{
    PublishedLapsRemaining,
    FixedLapTotal,
    TimedLiveClock,
    TimedLiveClockHeldCleanPace,
    TimedPreGreenEstimate,
    TimedExpiredFinalLap,
    MissingActiveClock,
    Unavailable,
    TimedWaitingForCleanPace,
    FixedLocalFinishProjection,
    FixedCheckeredPending
}

internal enum LiveRaceLapBudgetConfidence
{
    Authoritative,
    High,
    Medium,
    Low,
    Blocked
}

internal enum LiveRaceLapBudgetStateFlag
{
    PreGreen,
    BoundaryRisk,
    LeaderProgressMissing,
    StrategyProgressMissing,
    PaceSeedOnly,
    PaceContaminated,
    FrontPackPaceDisagreement,
    OwnCheckeredPending,
    SessionFinished,
    ContradictoryFields,
    PublishedFieldTransient,
    ClockExpired,
    ClockMissing,
    StrategyPaceFallback,
    CleanPaceUnavailable,
    LeaderPaceProvisional
}
