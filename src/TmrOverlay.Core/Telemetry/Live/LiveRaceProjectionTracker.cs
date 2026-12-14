using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal sealed class LiveRaceProjectionTracker
{
    internal const int MinimumRollingLapCount = 3;
    internal const double SlowLapOutlierMultiplier = 1.18d;
    internal static readonly TimeSpan MaximumRollingWindow = TimeSpan.FromMinutes(20);
    private const int MaximumRollingLapCount = 8;

    private readonly Dictionary<int, PaceWindow> _overallPaceByCar = [];
    private readonly PaceWindow _referenceClassPace = new("rolling class leader pace");
    private readonly PaceWindow _teamPace = new("rolling team pace");
    private bool _paceTransitionActive;
    private bool _wasYellow;
    private bool? _wetPaceContext;
    private bool _weatherPaceReset;

    public void Reset()
    {
        _overallPaceByCar.Clear();
        _referenceClassPace.Reset();
        _teamPace.Reset();
        _paceTransitionActive = false;
        _wasYellow = false;
        _wetPaceContext = null;
        _weatherPaceReset = false;
    }

    public LiveRaceProjectionModel Update(
        HistoricalSessionContext context,
        HistoricalTelemetrySample sample,
        LiveRaceModels models)
    {
        if (!IsRaceSession(context, models.Session))
        {
            Reset();
            return LiveRaceProjectionModel.Empty;
        }

        var timestamp = sample.CapturedAtUtc;
        var session = models.Session;
        var raceProgress = models.RaceProgress;
        var yellow = LiveRaceControlFlags.HasYellowFamily(sample.SessionFlags);
        var globalExclusion = sample.SessionState is { } state && state != 4 || yellow;
        UpdateWetPaceContext(sample.TrackWetness);
        if (yellow && !_wasYellow)
        {
            foreach (var contender in _overallPaceByCar.Values)
            {
                contender.MarkExistingLapsExcluded();
            }
            _referenceClassPace.MarkExistingLapsExcluded();
            _teamPace.MarkExistingLapsExcluded();
        }

        _wasYellow = yellow;

        var (overallLeaderPace, acceptedLeaderLap) = TrackOverallPace(sample, globalExclusion);

        _referenceClassPace.Update(
            timestamp,
            new PaceObservation(
                FocusClassLeaderCarIdx(sample) ?? sample.ClassLeaderCarIdx,
                FocusClassLeaderLapCompleted(sample) ?? sample.ClassLeaderLapCompleted,
                FocusClassLeaderLapDistPct(sample) ?? sample.ClassLeaderLapDistPct,
                FocusClassLeaderLastLapTimeSeconds(sample) ?? sample.ClassLeaderLastLapTimeSeconds,
                FocusClassLeaderBestLapTimeSeconds(sample) ?? sample.ClassLeaderBestLapTimeSeconds,
                OnPitRoad: false),
            globalExclusion);

        _teamPace.Update(
            timestamp,
            new PaceObservation(
                sample.PlayerCarIdx,
                sample.TeamLapCompleted is { } teamLapCompleted && teamLapCompleted >= 0
                    ? teamLapCompleted
                    : sample.LapCompleted,
                ValidLapDistPct(sample.TeamLapDistPct) ?? ValidLapDistPct(sample.LapDistPct),
                sample.TeamLastLapTimeSeconds ?? sample.LapLastLapTimeSeconds,
                sample.TeamBestLapTimeSeconds ?? sample.LapBestLapTimeSeconds,
                sample.TeamOnPitRoad == true || sample.OnPitRoad || sample.PlayerCarInPitStall),
            globalExclusion);

        var running = session.SessionState == 4;
        _paceTransitionActive = running
            && (LiveRaceControlFlags.HasFullCourseCaution(sample.SessionFlags)
                || (_paceTransitionActive && !acceptedLeaderLap));
        var paceTransition = _paceTransitionActive
            || (running && LiveRaceControlFlags.HasFullCoursePaceTransition(sample.SessionFlags));
        var provisional = overallLeaderPace.Value is not { } leaderLap
            || overallLeaderPace.SampleCount < MinimumRollingLapCount
            || overallLeaderPace.LastSampleUtc is not { } observed
            || (timestamp - observed).TotalSeconds > 2.5d * leaderLap;
        return BuildProjection(context, models, paceTransition, overallLeaderPace, sample.LeaderCarIdx, provisional);
    }

    private LiveRaceProjectionModel BuildProjection(
        HistoricalSessionContext context, LiveRaceModels models, bool paceTransitionActive,
        PaceSelection overallLeaderPace, int? overallLeaderCarIdx, bool provisional)
    {
        var session = models.Session;
        var raceProgress = models.RaceProgress;
        var referenceClassPace = _referenceClassPace.Selection();
        var teamPace = _teamPace.Selection();
        var lapBudgetPace = overallLeaderPace.Value ?? (paceTransitionActive ? null : raceProgress.RacePaceSeconds);
        var lapBudgetPaceSource = overallLeaderPace.Value is not null
            ? overallLeaderPace.Source
            : raceProgress.RacePaceSource;
        var lapEstimate = LiveRaceProgressProjector.EstimateLapsRemaining(
            context,
            session,
            raceProgress.StrategyCarProgressLaps,
            raceProgress.OverallLeaderProgressLaps,
            raceProgress.ClassLeaderProgressLaps,
            lapBudgetPace,
            lapBudgetPaceSource,
            new LiveRaceLapBudgetOptions(PaceContaminated: paceTransitionActive,
                CleanRacePaceSeconds: overallLeaderPace.Value,
                StrategyPaceSeconds: teamPace.Value ?? (paceTransitionActive ? null : raceProgress.StrategyLapTimeSeconds),
                StrategyPaceSource: teamPace.Value is not null ? teamPace.Source : raceProgress.StrategyLapTimeSource,
                LeaderPaceProvisional: provisional));
        var finishLap = EstimateFinishLap(context, session, raceProgress, lapBudgetPace, lapEstimate.LapsRemaining);
        var classProjections = BuildClassProjections(
            context,
            models,
            referenceClassPace,
            finishLap,
            overallLeaderPace.Value,
            context.Car.CarClassShortName)
            .ToArray();

        var missing = new List<string>();
        if (overallLeaderPace.Value is null)
        {
            missing.Add("rolling-overall-leader-pace");
        }

        if (referenceClassPace.Value is null)
        {
            missing.Add("rolling-reference-class-pace");
        }

        if (teamPace.Value is null)
        {
            missing.Add("rolling-team-pace");
        }

        if (lapEstimate.LapsRemaining is null)
        {
            missing.Add("estimated-team-laps-remaining");
        }

        var hasData = overallLeaderPace.Value is not null
            || referenceClassPace.Value is not null
            || teamPace.Value is not null
            || lapEstimate.LapsRemaining is not null
            || paceTransitionActive
            || classProjections.Any(projection => projection.PaceSeconds is not null || projection.EstimatedLapsRemaining is not null);
        return new LiveRaceProjectionModel(
            HasData: hasData,
            Quality: overallLeaderPace.Value is not null && lapEstimate.LapsRemaining is not null
                ? LiveModelQuality.Reliable
                : hasData
                    ? LiveModelQuality.Partial
                    : LiveModelQuality.Unavailable,
            OverallLeaderPaceSeconds: overallLeaderPace.Value,
            OverallLeaderPaceSource: overallLeaderPace.Source,
            OverallLeaderPaceConfidence: overallLeaderPace.Confidence,
            ReferenceClassPaceSeconds: referenceClassPace.Value,
            ReferenceClassPaceSource: referenceClassPace.Source,
            ReferenceClassPaceConfidence: referenceClassPace.Confidence,
            TeamPaceSeconds: teamPace.Value,
            TeamPaceSource: teamPace.Source,
            TeamPaceConfidence: teamPace.Confidence,
            EstimatedFinishLap: finishLap,
            EstimatedTeamLapsRemaining: lapEstimate.LapsRemaining,
            EstimatedTeamLapsRemainingSource: lapEstimate.Source,
            ClassProjections: classProjections,
            MissingSignals: missing)
        {
            PaceTransitionActive = paceTransitionActive,
            OverallLeaderPaceCarIdx = overallLeaderCarIdx,
            OverallLeaderPaceSampleCount = overallLeaderPace.SampleCount,
            OverallLeaderPaceObservedAtUtc = overallLeaderPace.LastSampleUtc,
            OverallLeaderPaceIsProvisional = provisional
        };
    }

    private void UpdateWetPaceContext(int wetness)
    {
        if (wetness is < 1 or > 7)
        {
            return;
        }

        var wet = wetness >= 2;
        if (_wetPaceContext is { } previous && previous != wet)
        {
            foreach (var contender in _overallPaceByCar.Values)
            {
                contender.ClearForConditionChange();
            }

            _referenceClassPace.ClearForConditionChange();
            _teamPace.ClearForConditionChange();
            _weatherPaceReset = true;
        }

        _wetPaceContext = wet;
    }

    private (PaceSelection Selection, bool AcceptedLap) TrackOverallPace(
        HistoricalTelemetrySample sample, bool globalExclusion)
    {
        var now = sample.CapturedAtUtc;
        HistoricalCarProximity? activeLeader = null;
        if (sample.AllCars is { } cars)
        {
            foreach (var car in cars)
            {
                if (car.CarIdx == sample.LeaderCarIdx)
                {
                    activeLeader = car;
                }
                else if (car.Position is > 0 and <= 4)
                {
                    // Warm nearby successors from observed scoring crossings.
                    OverallPace(car.CarIdx).Update(now, new PaceObservation(car.CarIdx,
                        car.LapCompleted, car.LapDistPct, null, null, car.OnPitRoad != false), globalExclusion);
                }
            }
        }

        if (sample.LeaderCarIdx is not { } leader || leader < 0)
        {
            return (PaceSelection.Unavailable, false);
        }

        var window = OverallPace(leader);
        var onPitRoad = activeLeader?.OnPitRoad == true;
        var accepted = window.Update(now, new PaceObservation(leader, sample.LeaderLapCompleted,
            sample.LeaderLapDistPct, sample.LeaderLastLapTimeSeconds, sample.LeaderBestLapTimeSeconds,
            onPitRoad), globalExclusion);
        var selected = window.Selection(allowProvisional: true);
        if (selected.Value is null && !_weatherPaceReset && !_paceTransitionActive && !globalExclusion && !onPitRoad
            && LiveRaceProgressProjector.ValidLapTime(sample.LeaderLastLapTimeSeconds) is { } last
            && !PaceWindow.IsObviousNonCleanLap(last, sample.LeaderBestLapTimeSeconds))
        {
            selected = new PaceSelection(last, "overall leader own last lap (provisional)", 0.35d);
        }

        return (selected, accepted);
    }

    private PaceWindow OverallPace(int carIdx)
    {
        if (!_overallPaceByCar.TryGetValue(carIdx, out var window))
        {
            window = new PaceWindow("rolling overall leader pace", useObservedCrossings: true);
            _overallPaceByCar.Add(carIdx, window);
        }

        return window;
    }

    private IEnumerable<LiveClassRaceProjection> BuildClassProjections(
        HistoricalSessionContext context,
        LiveRaceModels models,
        PaceSelection referenceClassPace,
        double? overallFinishLap,
        double? overallPaceSeconds,
        string? fallbackClassName)
    {
        var scoring = models.Scoring;
        if (!scoring.HasData)
        {
            yield break;
        }

        foreach (var group in scoring.ClassGroups)
        {
            var leader = group.Rows
                .OrderBy(row => row.ClassPosition ?? int.MaxValue)
                .ThenBy(row => row.OverallPosition ?? int.MaxValue)
                .FirstOrDefault();
            var leaderTiming = leader is null ? null : models.Timing.OverallRows
                .FirstOrDefault(row => row.CarIdx == leader.CarIdx);
            var pace = group.IsReferenceClass && referenceClassPace.Value is not null
                ? referenceClassPace
                : SelectScoringClassPace(leader);
            var classProgress = leaderTiming?.ProgressLaps
                ?? (group.IsReferenceClass ? models.RaceProgress.ClassLeaderProgressLaps : null)
                ?? leader?.LapsComplete;
            var lapsRemaining = EstimateClassLapsRemaining(
                context,
                models.Session,
                classProgress,
                pace.Value,
                models.RaceProgress.OverallLeaderProgressLaps,
                overallFinishLap,
                overallPaceSeconds,
                leader?.OverallPosition == 1);
            yield return new LiveClassRaceProjection(
                CarClass: group.CarClass,
                ClassName: string.IsNullOrWhiteSpace(group.ClassName)
                    ? fallbackClassName ?? "Class"
                    : group.ClassName,
                PaceSeconds: pace.Value,
                PaceSource: pace.Source,
                PaceConfidence: pace.Confidence,
                EstimatedLapsRemaining: lapsRemaining.Value,
                EstimatedLapsRemainingSource: lapsRemaining.Source);
        }
    }

    private static PaceSelection SelectScoringClassPace(LiveScoringRow? leader)
    {
        if (LiveRaceProgressProjector.ValidLapTime(leader?.LastLapTimeSeconds) is { } lastLap)
        {
            return new PaceSelection(lastLap, "class leader last lap", 0.35d);
        }

        if (LiveRaceProgressProjector.ValidLapTime(leader?.BestLapTimeSeconds) is { } bestLap)
        {
            return new PaceSelection(bestLap, "class leader best lap", 0.25d);
        }

        return PaceSelection.Unavailable;
    }

    private static RaceLapEstimate EstimateClassLapsRemaining(
        HistoricalSessionContext context,
        LiveSessionModel session,
        double? classLeaderProgress,
        double? paceSeconds,
        double? overallLeaderProgress,
        double? overallFinishLap,
        double? overallPaceSeconds,
        bool leadsOverall)
    {
        if (IsRacePreGreen(context, session))
        {
            return new RaceLapEstimate(null, "unavailable");
        }

        if (session.SessionState is >= 6)
        {
            return new RaceLapEstimate(0d, "session ended");
        }

        if (leadsOverall && ValidLapCount(session.SessionLapsRemain) is { } lapsRemaining)
        {
            return new RaceLapEstimate(lapsRemaining, "session laps remain");
        }

        if (classLeaderProgress is { } progress
            && overallLeaderProgress is { } overallProgress
            && overallFinishLap is { } finish
            && finish >= overallProgress
            && LiveRaceProgressProjector.ValidLapTime(overallPaceSeconds) is { } overallPace
            && LiveRaceProgressProjector.ValidLapTime(paceSeconds) is { } classPace)
        {
            var secondsToFinish = (finish - overallProgress) * overallPace;
            var finishProgress = Math.Ceiling(progress + secondsToFinish / classPace - 0.000001d);
            return new RaceLapEstimate(Math.Max(0d, finishProgress - progress), "projected class finish");
        }

        if (session.SessionTimeRemainSeconds is { } remaining
            && remaining > 0d
            && LiveRaceProgressProjector.ValidLapTime(paceSeconds) is { } pace)
        {
            var current = classLeaderProgress ?? 0d;
            var finishProgress = Math.Ceiling(current + remaining / pace);
            return new RaceLapEstimate(Math.Max(0d, finishProgress - current), "timed class estimate");
        }

        return new RaceLapEstimate(null, "unavailable");
    }

    private static double? EstimateFinishLap(
        HistoricalSessionContext context,
        LiveSessionModel session,
        LiveRaceProgressModel raceProgress,
        double? racePaceSeconds,
        double? estimatedTeamLapsRemaining)
    {
        var timedRace = LiveRaceLapBudgetEstimator.IsTimedRace(context, session);
        if (session.SessionState is >= 6
            || (session.SessionState == 5 && !timedRace)
            || session.TimedFinish != LiveTimedRaceFinish.Unobserved)
        {
            return raceProgress.OverallLeaderProgressLaps
                ?? raceProgress.ClassLeaderProgressLaps
                ?? raceProgress.StrategyCarProgressLaps;
        }

        if (timedRace && (session.SessionState == 5 || session.SessionTimeRemainSeconds == 0d))
        {
            return raceProgress.OverallLeaderProgressLaps is { } pendingLeaderProgress
                ? Math.Floor(pendingLeaderProgress) + 1d
                : null;
        }

        if (!IsTimedOrUnlimitedSession(context, session)
            && ValidLapCount(session.SessionLapsTotal) is { } lapTotal)
        {
            return lapTotal;
        }

        if (!IsRacePreGreen(context, session)
            && raceProgress.OverallLeaderProgressLaps is { } leaderProgress
            && session.SessionTimeRemainSeconds is { } remainingSeconds
            && remainingSeconds > 0d
            && LiveRaceProgressProjector.ValidLapTime(racePaceSeconds) is { } racePace)
        {
            return Math.Ceiling(leaderProgress + remainingSeconds / racePace);
        }

        return raceProgress.StrategyCarProgressLaps is { } strategyProgress && estimatedTeamLapsRemaining is { } remaining
            ? strategyProgress + remaining
            : null;
    }

    private static bool IsRacePreGreen(HistoricalSessionContext context, LiveSessionModel session)
    {
        return session.SessionState is >= 1 and <= 3
            && IsRaceSession(context, session);
    }

    private static bool IsRaceSession(HistoricalSessionContext context, LiveSessionModel session)
    {
        return ContainsRace(context.Session.SessionType)
            || ContainsRace(context.Session.SessionName)
            || ContainsRace(context.Session.EventType)
            || ContainsRace(session.SessionType)
            || ContainsRace(session.SessionName)
            || ContainsRace(session.EventType);
    }

    private static bool IsTimedOrUnlimitedSession(HistoricalSessionContext context, LiveSessionModel session)
    {
        return ContainsUnlimited(context.Session.SessionLaps)
            || session.SessionLapsTotal is >= 32000
            || session.SessionLapsRemain is >= 32000;
    }

    private static bool ContainsUnlimited(string? value)
    {
        return value?.IndexOf("unlimited", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool ContainsRace(string? value)
    {
        return value?.IndexOf("race", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static int? FocusClassLeaderCarIdx(HistoricalTelemetrySample sample)
    {
        return sample.FocusClassLeaderCarIdx ?? sample.ClassLeaderCarIdx;
    }

    private static int? FocusClassLeaderLapCompleted(HistoricalTelemetrySample sample)
    {
        return sample.FocusClassLeaderLapCompleted ?? sample.ClassLeaderLapCompleted;
    }

    private static double? FocusClassLeaderLapDistPct(HistoricalTelemetrySample sample)
    {
        return ValidLapDistPct(sample.FocusClassLeaderLapDistPct) ?? ValidLapDistPct(sample.ClassLeaderLapDistPct);
    }

    private static double? FocusClassLeaderLastLapTimeSeconds(HistoricalTelemetrySample sample)
    {
        return sample.FocusClassLeaderLastLapTimeSeconds ?? sample.ClassLeaderLastLapTimeSeconds;
    }

    private static double? FocusClassLeaderBestLapTimeSeconds(HistoricalTelemetrySample sample)
    {
        return sample.FocusClassLeaderBestLapTimeSeconds ?? sample.ClassLeaderBestLapTimeSeconds;
    }

    private static double? ValidLapDistPct(double? value)
    {
        return value is { } pct && IsFinite(pct) && pct >= 0d && pct <= 1.000001d
            ? Math.Clamp(pct, 0d, 1d)
            : null;
    }

    private static double? ValidLapCount(int? laps)
    {
        return laps is { } lapCount && lapCount > 0 && lapCount < 32000 && lapCount <= 1000
            ? lapCount
            : null;
    }

    private static bool IsFinite(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    private sealed class PaceWindow
    {
        private const double MaximumCrossingGapSeconds = 2d;
        private readonly string _sourcePrefix;
        private readonly bool _useObservedCrossings;
        private readonly Dictionary<int, PaceCarState> _states = [];
        private readonly List<PaceLapSample> _samples = [];

        public PaceWindow(string sourcePrefix, bool useObservedCrossings = false)
        {
            _sourcePrefix = sourcePrefix;
            _useObservedCrossings = useObservedCrossings;
        }

        public void Reset()
        {
            _states.Clear();
            _samples.Clear();
        }

        public void ClearForConditionChange()
        {
            _samples.Clear();
            MarkExistingLapsExcluded();
        }

        public void MarkExistingLapsExcluded()
        {
            foreach (var (carIdx, state) in _states.ToArray())
            {
                _states[carIdx] = state with { LapHadExcludedCondition = true };
            }
        }

        public bool Update(DateTimeOffset timestampUtc, PaceObservation observation, bool globalExclusion)
        {
            Prune(timestampUtc);
            if (observation.CarIdx is not { } carIdx
                || observation.LapCompleted is not { } lapCompleted
                || observation.LapDistPct is not { } lapDistPct || lapDistPct is not (>= 0d and <= 1d)
                || lapCompleted < 0)
            {
                return false;
            }

            var excludedNow = globalExclusion || observation.OnPitRoad;
            var accepted = false;
            DateTimeOffset? crossing = null;
            if (_states.TryGetValue(carIdx, out var previous))
            {
                var completedLaps = lapCompleted - previous.LapCompleted;
                if (completedLaps == 1 && previous.LapDistPct >= 0.70d && lapDistPct <= 0.30d)
                {
                    var tickSeconds = (timestampUtc - previous.CapturedAtUtc).TotalSeconds;
                    if (_useObservedCrossings && tickSeconds is > 0d and <= MaximumCrossingGapSeconds)
                    {
                        var fractionToLine = (1d - previous.LapDistPct) / (1d - previous.LapDistPct + lapDistPct);
                        if (double.IsFinite(fractionToLine))
                        {
                            crossing = previous.CapturedAtUtc.AddSeconds(tickSeconds * fractionToLine);
                        }
                    }

                    var measured = crossing is { } current && previous.CrossingAtUtc is { } last
                        ? (current - last).TotalSeconds : (double?)null;
                    accepted = TryAddLap(observation.LastLapTimeSeconds ?? measured,
                        observation.BestLapTimeSeconds, timestampUtc, previous.LapHadExcludedCondition || excludedNow);
                }
                else if (completedLaps == 0)
                {
                    crossing = previous.CrossingAtUtc;
                    var gap = (timestampUtc - previous.CapturedAtUtc).TotalSeconds;
                    excludedNow |= previous.LapHadExcludedCondition
                        || (_useObservedCrossings && observation.LastLapTimeSeconds is null
                            && (gap > MaximumCrossingGapSeconds || gap < 0d));
                }
            }

            _states[carIdx] = new PaceCarState(lapCompleted, lapDistPct, excludedNow, timestampUtc, crossing);
            return accepted;
        }

        public PaceSelection Selection(bool allowProvisional = false)
        {
            if (_samples.Count == 0 || (!allowProvisional && _samples.Count < MinimumRollingLapCount))
            {
                return PaceSelection.Unavailable;
            }

            var seconds = _samples
                .Select(sample => sample.Seconds)
                .OrderBy(value => value)
                .ToArray();
            var pace = seconds.Length >= 5
                ? seconds.Skip(1).Take(seconds.Length - 2).Average()
                : seconds[seconds.Length / 2];
            var confidence = Math.Min(0.95d, 0.45d + _samples.Count * 0.06d);
            return new PaceSelection(
                pace,
                $"{_sourcePrefix} ({_samples.Count} clean laps)",
                confidence, _samples.Count, _samples[^1].TimestampUtc);
        }

        private bool TryAddLap(double? seconds, double? bestLapSeconds, DateTimeOffset timestampUtc, bool excluded)
        {
            if (excluded || LiveRaceProgressProjector.ValidLapTime(seconds) is not { } lapSeconds)
            {
                return false;
            }

            if (IsObviousNonCleanLap(lapSeconds, bestLapSeconds))
            {
                return false;
            }

            if (IsOutlier(lapSeconds))
            {
                return false;
            }

            _samples.Add(new PaceLapSample(lapSeconds, timestampUtc));
            if (_samples.Count > MaximumRollingLapCount)
            {
                _samples.RemoveAt(0);
            }

            return true;
        }

        public static bool IsObviousNonCleanLap(double seconds, double? bestLapSeconds)
        {
            return LiveRaceProgressProjector.ValidLapTime(bestLapSeconds) is { } best
                && (seconds > best * 1.20d || seconds < best * 0.82d);
        }

        private bool IsOutlier(double seconds)
        {
            if (_samples.Count < MinimumRollingLapCount)
            {
                return false;
            }

            var median = _samples
                .Select(sample => sample.Seconds)
                .OrderBy(value => value)
                .ElementAt(_samples.Count / 2);
            return seconds < median * 0.82d || seconds > median * SlowLapOutlierMultiplier;
        }

        private void Prune(DateTimeOffset timestampUtc)
        {
            _samples.RemoveAll(sample => timestampUtc - sample.TimestampUtc > MaximumRollingWindow);
        }
    }

    private readonly record struct PaceObservation(
        int? CarIdx,
        int? LapCompleted,
        double? LapDistPct,
        double? LastLapTimeSeconds,
        double? BestLapTimeSeconds,
        bool OnPitRoad);

    private readonly record struct PaceCarState(
        int LapCompleted,
        double LapDistPct,
        bool LapHadExcludedCondition,
        DateTimeOffset CapturedAtUtc,
        DateTimeOffset? CrossingAtUtc);

    private readonly record struct PaceLapSample(
        double Seconds,
        DateTimeOffset TimestampUtc);

    private readonly record struct PaceSelection(
        double? Value,
        string Source,
        double Confidence,
        int SampleCount = 0,
        DateTimeOffset? LastSampleUtc = null)
    {
        public static PaceSelection Unavailable { get; } = new(null, "unavailable", 0d);
    }

    private readonly record struct RaceLapEstimate(double? Value, string Source);
}
