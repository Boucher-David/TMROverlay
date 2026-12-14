using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal sealed record LiveSdkLapTime(int LapNumber, double Seconds);

internal sealed class LiveSdkLapHistory
{
    private const int Capacity = 3;
    private readonly Dictionary<int, CarHistory> _cars = [];
    private double? _sessionTime;

    public void Reset()
    {
        _cars.Clear();
        _sessionTime = null;
    }

    public IReadOnlyList<LiveSdkLapTime> Observe(HistoricalTelemetrySample sample, int? focusCarIdx)
    {
        if (_sessionTime is { } previousTime && sample.SessionTime < previousTime)
        {
            Reset();
        }
        _sessionTime = sample.SessionTime;

        if (sample.PlayerCarIdx is >= 0 and var player)
        {
            Update(player, sample.TeamLapCompleted ?? sample.LapCompleted,
                sample.TeamLastLapTimeSeconds ?? sample.LapLastLapTimeSeconds);
        }

        if (focusCarIdx is not int focus)
        {
            return [];
        }
        if (focus != sample.PlayerCarIdx)
        {
            Update(focus, sample.FocusLapCompleted, sample.FocusLastLapTimeSeconds);
        }

        return _cars.TryGetValue(focus, out var history) ? history.Laps : [];
    }

    private void Update(int carIdx, int? lap, double? lastTime)
    {
        if (lap is not (>= 0 and < 32767))
        {
            return;
        }
        var timing = LiveRaceProgressProjector.ValidLapTime(lastTime);
        if (!_cars.TryGetValue(carIdx, out var history) || lap < history.CompletedLap)
        {
            _cars[carIdx] = new CarHistory(lap.Value, timing);
            return;
        }

        if (lap > history.CompletedLap)
        {
            history.CompletedLap = lap.Value;
            history.WaitingForTime = true;
        }

        // Some SDK frames advance the lap counter before changing LastLapTime.
        // Wait for a new value before assigning a time to that completion.
        if (history.WaitingForTime && timing is { } seconds && timing != history.LastTime)
        {
            history.Laps = [new LiveSdkLapTime(lap.Value, seconds), .. history.Laps.Take(Capacity - 1)];
            history.WaitingForTime = false;
        }

        if (timing is not null)
        {
            history.LastTime = timing;
        }
    }

    private sealed class CarHistory(int completedLap, double? lastTime)
    {
        public int CompletedLap { get; set; } = completedLap;
        public double? LastTime { get; set; } = lastTime;
        public bool WaitingForTime { get; set; }
        public IReadOnlyList<LiveSdkLapTime> Laps { get; set; } = [];
    }
}
