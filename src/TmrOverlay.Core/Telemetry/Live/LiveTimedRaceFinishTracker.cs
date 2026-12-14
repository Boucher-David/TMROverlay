using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal enum LiveTimedRaceFinish
{
    Unobserved,
    LeaderCrossingObserved,
    LocalCrossingObserved,
    LocalCheckeredFlag
}

internal sealed class LiveTimedRaceFinishTracker
{
    private const int CheckeredBit = 0x00000001;
    private CarProgress? _lastLeader;
    private CarProgress? _lastLocal;
    private LiveTimedRaceFinish _finish;
    private int? _localCarIdx;

    public void Reset()
    {
        _lastLeader = null;
        _lastLocal = null;
        _finish = LiveTimedRaceFinish.Unobserved;
        _localCarIdx = null;
    }

    public LiveTimedRaceFinish Update(
        HistoricalSessionContext context, LiveSessionModel session, HistoricalTelemetrySample sample)
    {
        var fixedTotal = LiveRaceLapBudgetEstimator.IsRaceSession(context, session)
            ? LiveRaceLapBudgetEstimator.ScheduledFixedLapTotal(context, session) : null;
        if (fixedTotal is null && !LiveRaceLapBudgetEstimator.IsTimedRace(context, session))
        {
            Reset();
            return _finish;
        }

        var leader = Progress(sample.LeaderCarIdx, sample.LeaderLapCompleted, sample.LeaderLapDistPct);
        var local = Progress(sample.PlayerCarIdx, sample.TeamLapCompleted, sample.TeamLapDistPct)
            ?? Progress(sample.PlayerCarIdx, sample.LapCompleted, sample.LapDistPct);
        if (sample.PlayerCarIdx != _localCarIdx)
        {
            _localCarIdx = sample.PlayerCarIdx;
            _lastLocal = null;
            if (_finish is LiveTimedRaceFinish.LocalCrossingObserved or LiveTimedRaceFinish.LocalCheckeredFlag)
            {
                _finish = LiveTimedRaceFinish.LeaderCrossingObserved;
            }
        }

        var fixedFlag = fixedTotal is { } laps && (session.SessionState is >= 5
            || leader is { } current && current.CompletedLaps >= laps
            || (session.SessionFlags.GetValueOrDefault() & CheckeredBit) != 0);
        if (!fixedFlag && session.SessionState is < 5 && session.SessionTimeRemainSeconds is > 0d)
        {
            // Explicitly reopening a running clock can precede a later finish.
            _finish = LiveTimedRaceFinish.Unobserved;
        }
        else if (fixedFlag || session.SessionState is >= 5
            || (fixedTotal is null && session.SessionState is null or 4 && session.SessionTimeRemainSeconds == 0d))
        {
            var leaderCrossed = CrossedLine(_lastLeader, leader);
            var localCrossed = CrossedLine(_lastLocal, local);
            if (sample.PlayerCarIdx is >= 0 and var player
                && sample.AllCars?.Any(car => car.CarIdx == player && (car.SessionFlags.GetValueOrDefault() & CheckeredBit) != 0) == true)
            {
                _finish = LiveTimedRaceFinish.LocalCheckeredFlag;
            }
            else if (_finish is not (LiveTimedRaceFinish.LocalCrossingObserved or LiveTimedRaceFinish.LocalCheckeredFlag))
            {
                if (localCrossed && (_finish == LiveTimedRaceFinish.LeaderCrossingObserved
                    || (leaderCrossed && leader!.Value.CarIdx == local!.Value.CarIdx)))
                {
                    _finish = LiveTimedRaceFinish.LocalCrossingObserved;
                }
                else if (leaderCrossed || (fixedFlag && leader is { } finisher && finisher.CompletedLaps >= fixedTotal)
                    || (session.SessionFlags.GetValueOrDefault() & CheckeredBit) != 0)
                {
                    // A global flag can qualify later local crossings. If both
                    // cars cross in the same packet without a known order, wait
                    // for positive local proof instead of assuming who crossed first.
                    _finish = LiveTimedRaceFinish.LeaderCrossingObserved;
                }
            }
        }

        _lastLeader = leader;
        _lastLocal = local;
        return _finish;
    }

    private static CarProgress? Progress(int? carIdx, int? completedLaps, double? fraction) =>
        carIdx is >= 0 && completedLaps is >= 0 && fraction is >= 0d and <= 1d
            ? new CarProgress(carIdx.Value, completedLaps.Value, fraction.Value)
            : null;

    private static bool CrossedLine(CarProgress? previous, CarProgress? current) =>
        previous is { Fraction: >= 0.70d } before
        && current is { Fraction: <= 0.30d } after
        && before.CarIdx == after.CarIdx
        && after.CompletedLaps - before.CompletedLaps == 1;

    private readonly record struct CarProgress(int CarIdx, int CompletedLaps, double Fraction);
}
