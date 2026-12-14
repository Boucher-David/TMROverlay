using TmrOverlay.App.Overlays.BrowserSources;

namespace TmrOverlay.App.Localhost;

internal sealed class PitWallCapture
{
    private static readonly TimeSpan WorkspaceLifetime = TimeSpan.FromSeconds(20);
    private const int MaximumWorkspaces = 4;
    private readonly object _gate = new();
    private readonly Dictionary<string, PitWallWorkspaceEvidence> _workspaces = new(StringComparer.Ordinal);

    public void Reset()
    {
        lock (_gate) _workspaces.Clear();
    }

    public void RecordBatch(string clientId, PitWallServedBatch batch)
    {
        lock (_gate)
        {
            if (_workspaces.TryGetValue(clientId, out var current))
            {
                if (batch.GeneratedAtUtc >= current.Served.GeneratedAtUtc)
                {
                    _workspaces[clientId] = current with { Served = batch };
                }
                return;
            }

            if (_workspaces.Count == MaximumWorkspaces)
            {
                _workspaces.Remove(_workspaces.MinBy(item => item.Value.Served.GeneratedAtUtc).Key);
            }
            _workspaces.Add(clientId, new PitWallWorkspaceEvidence(clientId, batch, null, null));
        }
    }

    public bool TryRecordReport(string clientId, PitWallBrowserReport report, DateTimeOffset now)
    {
        if (!report.IsValid()) return false;
        lock (_gate)
        {
            if (!_workspaces.TryGetValue(clientId, out var current)
                || report.GeneratedAtUtc > current.Served.GeneratedAtUtc
                || now - report.GeneratedAtUtc > WorkspaceLifetime
                || report.GeneratedAtUtc < current.Report?.GeneratedAtUtc)
            {
                return false;
            }

            _workspaces[clientId] = current with { Report = report, ReportReceivedAtUtc = now };
            return true;
        }
    }

    public PitWallWorkspaceEvidence[] Snapshot(DateTimeOffset now)
    {
        lock (_gate)
        {
            return _workspaces.Values
                .Where(value => now - value.Served.GeneratedAtUtc <= WorkspaceLifetime)
                .OrderByDescending(value => value.Served.GeneratedAtUtc)
                .ToArray();
        }
    }
}

internal sealed record PitWallServedBatch(
    DateTimeOffset GeneratedAtUtc, long TelemetrySequence, int? SessionTick,
    BrowserOverlayDisplayModel WorkspaceModel, IReadOnlyDictionary<string, BrowserOverlayDisplayModel> Panels,
    IReadOnlyDictionary<string, string> PanelErrors);

internal sealed record PitWallWorkspaceEvidence(
    string ClientId, PitWallServedBatch Served, PitWallBrowserReport? Report, DateTimeOffset? ReportReceivedAtUtc);

internal sealed record PitWallBrowserReport(
    DateTimeOffset GeneratedAtUtc, long TelemetrySequence, int ViewportWidth, int ViewportHeight, double DevicePixelRatio, int? PinnedCarIdx,
    string? TimingScope, int VisibleTimingRows, PitWallRenderTiming WorkspaceRender, PitWallRenderTiming ModelFetch,
    PitWallRenderTiming? LongTasks, int ErrorCount, string? LastError, PitWallPanelReport[] Panels)
{
    public bool IsValid() => GeneratedAtUtc != default && TelemetrySequence >= 0
        && ViewportWidth is >= 0 and <= 32768 && ViewportHeight is >= 0 and <= 32768
        && DevicePixelRatio is > 0 and <= 64
        && PinnedCarIdx is null or (>= 0 and <= 4095) && VisibleTimingRows is >= 0 and <= 4096
        && TimingScope is "class" or "overall" or "near"
        && WorkspaceRender?.IsValid() == true && ModelFetch?.IsValid() == true
        && (LongTasks is null || LongTasks.IsValid()) && Panels is { Length: <= 24 }
        && ErrorCount is >= 0 and <= 10000 && IsErrorName(LastError)
        && Panels.All(panel => panel?.IsValid() == true);

    public static bool IsErrorName(string? value) =>
        value is null || value.Length <= 48 && value.All(char.IsAsciiLetterOrDigit);
}

internal sealed record PitWallPanelReport(
    string PanelId, DateTimeOffset? GeneratedAtUtc, bool Visible, double Width, double Height,
    double ContentWidth, double ContentHeight, PitWallRenderTiming? Render, int ErrorCount, string? LastError)
{
    public bool IsValid() => PanelId is { Length: > 0 and <= 48 }
        && PanelId.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
        && InRange(Width) && InRange(Height) && InRange(ContentWidth) && InRange(ContentHeight)
        && (Render is null || Render.IsValid()) && ErrorCount is >= 0 and <= 10000
        && PitWallBrowserReport.IsErrorName(LastError);

    private static bool InRange(double value) => value is >= 0 and <= 32768;
}

internal sealed record PitWallRenderTiming(int Count, double TotalMilliseconds, double MaximumMilliseconds)
{
    public bool IsValid() => Count is >= 0 and <= 10000
        && MaximumMilliseconds is >= 0 and <= 60000 && TotalMilliseconds >= MaximumMilliseconds
        && TotalMilliseconds <= 600000;
}
