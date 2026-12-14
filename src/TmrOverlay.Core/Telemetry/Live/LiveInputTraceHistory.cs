using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal readonly record struct LiveInputTraceSample(
    double Seconds,
    double? Throttle,
    double? Brake,
    double? Clutch,
    bool BrakeAbsActive,
    bool StartsSegment);

internal sealed class LiveInputTraceHistory
{
    public const int WindowSeconds = 9;
    public const int MaximumSamples = 1152;
    private const double DiscontinuitySeconds = 0.1d;

    private readonly Queue<LiveInputTraceSample> _samples = new();
    private int? _playerCarIdx;
    private int? _lastTick;
    private double? _lastSampleSeconds;
    private bool _inputsWereMissing;

    public void Record(HistoricalTelemetrySample sample, LiveInputTelemetryModel inputs)
    {
        var seconds = double.IsFinite(sample.SessionTime) && sample.SessionTime >= 0d
            ? sample.SessionTime
            : sample.CapturedAtUtc.ToUnixTimeMilliseconds() / 1000d;
        if (_playerCarIdx != sample.PlayerCarIdx
            || (_lastSampleSeconds is { } previous && seconds < previous - DiscontinuitySeconds))
        {
            Reset();
            _playerCarIdx = sample.PlayerCarIdx;
        }

        if (_lastTick == sample.SessionTick || seconds <= _lastSampleSeconds)
        {
            return;
        }

        var startsSegment = _inputsWereMissing
            || _lastSampleSeconds is null
            || seconds - _lastSampleSeconds.Value > DiscontinuitySeconds;
        _lastTick = sample.SessionTick;
        _lastSampleSeconds = seconds;
        _inputsWereMissing = !inputs.HasPedalInputs;
        if (!_inputsWereMissing)
        {
            _samples.Enqueue(new LiveInputTraceSample(
                seconds, inputs.Throttle, inputs.Brake, inputs.Clutch,
                inputs.BrakeAbsActive == true, startsSegment));
        }

        while (_samples.Count > MaximumSamples
            || (_samples.TryPeek(out var first) && first.Seconds < seconds - WindowSeconds))
        {
            _samples.Dequeue();
        }
    }

    public LiveInputTraceSample[] Snapshot() => _samples.ToArray();

    public void Reset()
    {
        _samples.Clear();
        _playerCarIdx = null;
        _lastTick = null;
        _lastSampleSeconds = null;
        _inputsWereMissing = false;
    }
}
