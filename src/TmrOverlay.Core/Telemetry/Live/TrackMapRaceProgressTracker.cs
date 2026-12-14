using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal sealed class TrackMapRaceProgressTracker
{
    private const double MaximumContinuousProgressChange = 0.4d;
    private const double MaximumBackwardProgress = 0.04d;
    private const double ReacquireAfterSeconds = 1d;

    private readonly Dictionary<int, ProgressSample> _confirmed = [];
    private readonly HashSet<int> _seen = [];
    private DateTimeOffset? _lastFrameAt;
    private double? _lastSessionTime;

    public void Reset()
    {
        _confirmed.Clear();
        _lastFrameAt = null;
        _lastSessionTime = null;
    }

    public IReadOnlySet<int>? Update(HistoricalTelemetrySample sample, IReadOnlyList<LiveTimingRow> cars)
    {
        if (_lastSessionTime is { } previousTime && sample.SessionTime < previousTime
            || _lastFrameAt is { } previousAt && (sample.CapturedAtUtc - previousAt).TotalSeconds > ReacquireAfterSeconds)
        {
            Reset();
        }

        _lastSessionTime = sample.SessionTime;
        _lastFrameAt = sample.CapturedAtUtc;
        _seen.Clear();
        HashSet<int>? unsettled = null;

        foreach (var car in cars)
        {
            if (!car.HasSpatialProgress || car.LapCompleted is not >= 0
                || car.LapDistPct is not (>= 0d and <= 1d) || car.TrackSurface < 0)
            {
                continue;
            }

            _seen.Add(car.CarIdx);
            var progress = car.LapCompleted.Value + car.LapDistPct.Value;
            if (_confirmed.TryGetValue(car.CarIdx, out var previous))
            {
                var advance = progress - previous.Progress;
                var discontinuity = advance is > MaximumContinuousProgressChange or < -MaximumBackwardProgress;
                if (discontinuity && (sample.CapturedAtUtc - previous.At).TotalSeconds <= ReacquireAfterSeconds)
                {
                    // The progress fraction and completed-lap counter can update on different ticks at S/F.
                    (unsettled ??= []).Add(car.CarIdx);
                    continue;
                }
            }

            _confirmed[car.CarIdx] = new ProgressSample(progress, sample.CapturedAtUtc);
        }

        if (_seen.Count != _confirmed.Count)
        {
            foreach (var carIdx in _confirmed.Keys.Where(carIdx => !_seen.Contains(carIdx)).ToArray())
            {
                _confirmed.Remove(carIdx);
            }
        }

        return unsettled;
    }

    private readonly record struct ProgressSample(double Progress, DateTimeOffset At);
}
