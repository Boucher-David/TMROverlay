using System.Diagnostics;

namespace TmrOverlay.App.Diagnostics.Lan;

internal sealed class SettingsInputTrace
{
    internal const int Capacity = 64;

    private readonly object _sync = new();
    private readonly Queue<SettingsInputEvent> _events = new(Capacity);
    private DateTimeOffset? _lastHeartbeatAtUtc;
    private long _heartbeatCount;
    private long _sequence;

    public void Heartbeat()
    {
        lock (_sync)
        {
            _lastHeartbeatAtUtc = DateTimeOffset.UtcNow;
            _heartbeatCount++;
        }
    }

    public void Record(string stage, string? tabId, string? target = null, long? started = null)
    {
        lock (_sync)
        {
            if (_events.Count == Capacity)
            {
                _events.Dequeue();
            }

            _events.Enqueue(new SettingsInputEvent(++_sequence, DateTimeOffset.UtcNow, stage, tabId, target,
                started is { } timestamp ? Math.Round(Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds, 2) : null));
        }
    }

    public SettingsInputTraceSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new SettingsInputTraceSnapshot(DateTimeOffset.UtcNow, _lastHeartbeatAtUtc, _heartbeatCount, _events.ToArray());
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _events.Clear();
            _lastHeartbeatAtUtc = null;
            _heartbeatCount = 0;
        }
    }
}

internal sealed record SettingsInputTraceSnapshot(
    DateTimeOffset ObservedAtUtc,
    DateTimeOffset? LastHeartbeatAtUtc,
    long HeartbeatCount,
    IReadOnlyList<SettingsInputEvent> Events);

internal sealed record SettingsInputEvent(
    long Sequence,
    DateTimeOffset OccurredAtUtc,
    string Stage,
    string? TabId,
    string? Target,
    double? ElapsedMilliseconds);
