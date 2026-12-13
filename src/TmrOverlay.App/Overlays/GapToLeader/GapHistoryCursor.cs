using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.GapToLeader;

internal sealed class GapHistoryCursor
{
    private SessionKey? _session;
    private long? _lastSequence;
    private double _lastAxisSeconds;

    public bool TryAdvance(LiveTelemetrySnapshot snapshot, double axisSeconds, out bool reset)
    {
        reset = false;
        // The live store assigns a monotone sequence across reconnects and session updates.
        // A slow request may carry a snapshot older than the latest graph update.
        if (snapshot.Sequence <= _lastSequence)
        {
            return false;
        }

        var session = snapshot.Context.Session;
        var key = new SessionKey(snapshot.SourceId, session.SessionId, session.SubSessionId,
            session.SessionNum ?? session.CurrentSessionNum);
        reset = _session is not null && (_session != key || axisSeconds < _lastAxisSeconds - 0.001d);
        _session = key;
        _lastSequence = snapshot.Sequence;
        _lastAxisSeconds = axisSeconds;
        return true;
    }

    private sealed record SessionKey(string? SourceId, int? SessionId, int? SubSessionId, int? SessionNum);
}
