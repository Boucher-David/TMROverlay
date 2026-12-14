namespace TmrOverlay.App.Localhost;

internal sealed class LocalhostOverlayState
{
    public PitWallCapture PitWall { get; } = new();

    private static readonly TimeSpan RecentRequestWindow = TimeSpan.FromSeconds(10);
    private const int MaximumRecentRequestSamples = 25;

    private const string StatusDisabled = "disabled";
    private const string StatusFailed = "failed";
    private const string StatusListening = "listening";
    private const string StatusNotStarted = "not_started";
    private const string StatusStarting = "starting";
    private const string StatusStopped = "stopped";

    private readonly LocalhostOverlayOptions _options;
    private readonly object _sync = new();
    private readonly Dictionary<string, long> _routeCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pathCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _clientCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _routeClientCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pathClientCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _sourceUrlCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _sourceUrlClientCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _statusCodeCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pathStatusCodeCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<LocalhostOverlayRequestSample> _recentRequests = new();
    private readonly Queue<LocalhostOverlayPageEventSample> _recentPageEvents = new();
    private readonly Dictionary<string, long> _pageEventCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pageEventOverlayCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pageEventClientCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pageEventSourceUrlCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pageEventOverlayClientCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pageEventClientIdCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pageEventSourceUrlClientCounts = new(StringComparer.OrdinalIgnoreCase);
    private string _status;
    private DateTimeOffset? _startAttemptedAtUtc;
    private DateTimeOffset? _startedAtUtc;
    private DateTimeOffset? _stoppedAtUtc;
    private string? _lastError;
    private DateTimeOffset? _lastErrorAtUtc;
    private long _totalRequests;
    private long _successfulRequests;
    private long _failedRequests;
    private long _requestErrorCount;
    private DateTimeOffset? _lastRequestAtUtc;
    private string? _lastRequestMethod;
    private string? _lastRequestPath;
    private string? _lastRequestRoute;
    private int? _lastRequestStatusCode;
    private double? _lastRequestDurationMs;
    private string? _lastRequestError;
    private string? _lastRequestUserAgent;
    private string? _lastRequestClientKind;
    private string? _lastRequestSourceUrl;
    private DateTimeOffset? _lastPageEventAtUtc;
    private string? _lastPageEventKind;
    private string? _lastPageEventOverlayId;
    private string? _lastPageEventClientId;
    private string? _lastPageEventClientKind;
    private string? _lastPageEventSourceUrl;
    private bool? _lastPageEventShouldRender;
    private string? _lastPageEventStatus;
    private string? _lastPageEventError;

    public LocalhostOverlayState(LocalhostOverlayOptions options)
    {
        _options = options;
        _status = options.Enabled ? StatusNotStarted : StatusDisabled;
    }

    public string? ListeningPrefix
    {
        get
        {
            lock (_sync)
            {
                return _status == StatusListening ? _options.Prefix : null;
            }
        }
    }

    public void RecordDisabled()
    {
        lock (_sync)
        {
            _status = StatusDisabled;
            _stoppedAtUtc = null;
            _lastError = null;
            _lastErrorAtUtc = null;
        }
    }

    public void RecordStartAttempted()
    {
        lock (_sync)
        {
            _status = StatusStarting;
            _startAttemptedAtUtc = DateTimeOffset.UtcNow;
            _stoppedAtUtc = null;
            _lastError = null;
            _lastErrorAtUtc = null;
        }
    }

    public void RecordStarted()
    {
        lock (_sync)
        {
            _status = StatusListening;
            _startedAtUtc = DateTimeOffset.UtcNow;
            _stoppedAtUtc = null;
            _lastError = null;
            _lastErrorAtUtc = null;
        }
    }

    public void RecordStartFailed(Exception exception)
    {
        lock (_sync)
        {
            _status = StatusFailed;
            _lastError = exception.Message;
            _lastErrorAtUtc = DateTimeOffset.UtcNow;
        }
    }

    public void RecordStopped()
    {
        lock (_sync)
        {
            _stoppedAtUtc = DateTimeOffset.UtcNow;
            if (string.Equals(_status, StatusListening, StringComparison.Ordinal)
                || string.Equals(_status, StatusStarting, StringComparison.Ordinal))
            {
                _status = StatusStopped;
            }
        }
    }

    public void RecordRequest(
        string route,
        string method,
        string path,
        int statusCode,
        TimeSpan duration,
        string? userAgent = null,
        Exception? exception = null,
        string? sourceUrl = null)
    {
        var routeKey = string.IsNullOrWhiteSpace(route) ? "unknown" : route.Trim();
        var statusKey = statusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var failed = statusCode >= 400 || exception is not null;
        var clientKind = ClassifyClientKind(userAgent);
        var requestAtUtc = DateTimeOffset.UtcNow;
        var durationMs = Math.Round(duration.TotalMilliseconds, 3);
        lock (_sync)
        {
            _totalRequests++;
            if (failed)
            {
                _failedRequests++;
            }
            else
            {
                _successfulRequests++;
            }

            if (exception is not null)
            {
                _requestErrorCount++;
            }

            var pathKey = NormalizePathKey(path);
            var sourceUrlKey = NormalizeSourceUrlKey(sourceUrl) ?? pathKey;
            var pathStatusKey = PathStatusKey(pathKey, statusKey);
            var routeClientKey = $"{routeKey}|{clientKind}";
            var pathClientKey = $"{pathKey}|{clientKind}";
            var sourceUrlClientKey = $"{sourceUrlKey}|{clientKind}";
            _routeCounts[routeKey] = _routeCounts.GetValueOrDefault(routeKey) + 1;
            _pathCounts[pathKey] = _pathCounts.GetValueOrDefault(pathKey) + 1;
            _clientCounts[clientKind] = _clientCounts.GetValueOrDefault(clientKind) + 1;
            _routeClientCounts[routeClientKey] = _routeClientCounts.GetValueOrDefault(routeClientKey) + 1;
            _pathClientCounts[pathClientKey] = _pathClientCounts.GetValueOrDefault(pathClientKey) + 1;
            _sourceUrlCounts[sourceUrlKey] = _sourceUrlCounts.GetValueOrDefault(sourceUrlKey) + 1;
            _sourceUrlClientCounts[sourceUrlClientKey] = _sourceUrlClientCounts.GetValueOrDefault(sourceUrlClientKey) + 1;
            _statusCodeCounts[statusKey] = _statusCodeCounts.GetValueOrDefault(statusKey) + 1;
            _pathStatusCodeCounts[pathStatusKey] = _pathStatusCodeCounts.GetValueOrDefault(pathStatusKey) + 1;
            _lastRequestAtUtc = requestAtUtc;
            _lastRequestMethod = method;
            _lastRequestPath = pathKey;
            _lastRequestSourceUrl = sourceUrlKey;
            _lastRequestRoute = routeKey;
            _lastRequestStatusCode = statusCode;
            _lastRequestDurationMs = durationMs;
            _lastRequestError = exception?.Message;
            _lastRequestUserAgent = NormalizeUserAgent(userAgent);
            _lastRequestClientKind = clientKind;
            _recentRequests.Enqueue(new LocalhostOverlayRequestSample(
                AtUtc: requestAtUtc,
                Method: method,
                Path: pathKey,
                SourceUrl: sourceUrlKey,
                Route: routeKey,
                StatusCode: statusCode,
                DurationMs: durationMs,
                ClientKind: clientKind,
                UserAgent: _lastRequestUserAgent,
                Error: exception?.Message));
            while (_recentRequests.Count > MaximumRecentRequestSamples)
            {
                _recentRequests.Dequeue();
            }
        }
    }

    public LocalhostOverlaySnapshot Snapshot()
    {
        lock (_sync)
        {
            var capturedAtUtc = DateTimeOffset.UtcNow;
            var lastRequestAgeSeconds = _lastRequestAtUtc is { } lastRequestAtUtc
                ? Math.Max(0d, (capturedAtUtc - lastRequestAtUtc).TotalSeconds)
                : (double?)null;
            return new LocalhostOverlaySnapshot(
                Enabled: _options.Enabled,
                Port: _options.Port,
                Prefix: _options.Prefix,
                Status: _status,
                CapturedAtUtc: capturedAtUtc,
                StartAttemptedAtUtc: _startAttemptedAtUtc,
                StartedAtUtc: _startedAtUtc,
                StoppedAtUtc: _stoppedAtUtc,
                LastError: _lastError,
                LastErrorAtUtc: _lastErrorAtUtc,
                TotalRequests: _totalRequests,
                SuccessfulRequests: _successfulRequests,
                FailedRequests: _failedRequests,
                RequestErrorCount: _requestErrorCount,
                LastRequestAtUtc: _lastRequestAtUtc,
                LastRequestMethod: _lastRequestMethod,
                LastRequestPath: _lastRequestPath,
                LastRequestSourceUrl: _lastRequestSourceUrl,
                LastRequestRoute: _lastRequestRoute,
                LastRequestStatusCode: _lastRequestStatusCode,
                LastRequestDurationMs: _lastRequestDurationMs,
                LastRequestError: _lastRequestError,
                LastRequestUserAgent: _lastRequestUserAgent,
                LastRequestClientKind: _lastRequestClientKind,
                LastRequestAgeSeconds: lastRequestAgeSeconds,
                HasRecentRequests: lastRequestAgeSeconds is not null && lastRequestAgeSeconds <= RecentRequestWindow.TotalSeconds,
                RouteCounts: CopyCounts(_routeCounts),
                PathCounts: CopyCounts(_pathCounts),
                ClientCounts: CopyCounts(_clientCounts),
                RouteClientCounts: CopyCounts(_routeClientCounts),
                PathClientCounts: CopyCounts(_pathClientCounts),
                SourceUrlCounts: CopyCounts(_sourceUrlCounts),
                SourceUrlClientCounts: CopyCounts(_sourceUrlClientCounts),
                PathStatusCodeCounts: CopyCounts(_pathStatusCodeCounts),
                StatusCodeCounts: CopyCounts(_statusCodeCounts),
                RecentRequests: _recentRequests.ToArray(),
                LastPageEventAtUtc: _lastPageEventAtUtc,
                LastPageEventKind: _lastPageEventKind,
                LastPageEventOverlayId: _lastPageEventOverlayId,
                LastPageEventClientId: _lastPageEventClientId,
                LastPageEventClientKind: _lastPageEventClientKind,
                LastPageEventSourceUrl: _lastPageEventSourceUrl,
                LastPageEventShouldRender: _lastPageEventShouldRender,
                LastPageEventStatus: _lastPageEventStatus,
                LastPageEventError: _lastPageEventError,
                PageEventCounts: CopyCounts(_pageEventCounts),
                PageEventOverlayCounts: CopyCounts(_pageEventOverlayCounts),
                PageEventClientCounts: CopyCounts(_pageEventClientCounts),
                PageEventSourceUrlCounts: CopyCounts(_pageEventSourceUrlCounts),
                PageEventOverlayClientCounts: CopyCounts(_pageEventOverlayClientCounts),
                PageEventClientIdCounts: CopyCounts(_pageEventClientIdCounts),
                PageEventSourceUrlClientCounts: CopyCounts(_pageEventSourceUrlClientCounts),
                RecentPageEvents: _recentPageEvents.ToArray());
        }
    }

    public void RecordPageEvent(LocalhostOverlayPageEvent pageEvent)
    {
        var eventKind = NormalizeKey(pageEvent.Event, "unknown");
        var overlayId = NormalizeKey(pageEvent.OverlayId, "unknown");
        var clientKind = NormalizeClientKind(pageEvent.ClientKind);
        var clientId = NormalizeClientId(pageEvent.ClientId);
        var sourceUrl = NormalizeSourceUrlKey(pageEvent.SourceUrl);
        var recordedAtUtc = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            _lastPageEventAtUtc = recordedAtUtc;
            _lastPageEventKind = eventKind;
            _lastPageEventOverlayId = overlayId;
            _lastPageEventClientId = clientId;
            _lastPageEventClientKind = clientKind;
            _lastPageEventSourceUrl = sourceUrl;
            _lastPageEventShouldRender = pageEvent.ShouldRender;
            _lastPageEventStatus = NormalizeOptional(pageEvent.Status);
            _lastPageEventError = NormalizeOptional(pageEvent.Error);
            var overlayEventKey = $"{overlayId}|{eventKind}";
            var clientEventKey = $"{clientKind}|{eventKind}";
            var overlayClientKey = $"{overlayId}|{clientKind}";
            _pageEventCounts[eventKind] = _pageEventCounts.GetValueOrDefault(eventKind) + 1;
            _pageEventOverlayCounts[overlayEventKey] = _pageEventOverlayCounts.GetValueOrDefault(overlayEventKey) + 1;
            _pageEventClientCounts[clientEventKey] = _pageEventClientCounts.GetValueOrDefault(clientEventKey) + 1;
            _pageEventOverlayClientCounts[overlayClientKey] = _pageEventOverlayClientCounts.GetValueOrDefault(overlayClientKey) + 1;
            if (clientId is not null)
            {
                var clientIdKey = $"{overlayId}|{clientId}";
                _pageEventClientIdCounts[clientIdKey] = _pageEventClientIdCounts.GetValueOrDefault(clientIdKey) + 1;
            }

            if (sourceUrl is not null)
            {
                _pageEventSourceUrlCounts[sourceUrl] = _pageEventSourceUrlCounts.GetValueOrDefault(sourceUrl) + 1;
                var sourceUrlClientKey = $"{sourceUrl}|{clientKind}";
                _pageEventSourceUrlClientCounts[sourceUrlClientKey] = _pageEventSourceUrlClientCounts.GetValueOrDefault(sourceUrlClientKey) + 1;
            }

            _recentPageEvents.Enqueue(new LocalhostOverlayPageEventSample(
                AtUtc: recordedAtUtc,
                Event: eventKind,
                OverlayId: overlayId,
                ClientId: clientId,
                ClientKind: clientKind,
                SourceUrl: sourceUrl,
                ShouldRender: pageEvent.ShouldRender,
                Status: _lastPageEventStatus,
                Error: _lastPageEventError));
            while (_recentPageEvents.Count > MaximumRecentRequestSamples)
            {
                _recentPageEvents.Dequeue();
            }
        }
    }

    public static string PathStatusKey(string path, string statusCode)
    {
        return $"{NormalizePathKey(path)}|{statusCode}";
    }

    private static string NormalizePathKey(string? path)
    {
        return string.IsNullOrWhiteSpace(path) ? "/" : path.Trim();
    }

    private static string? NormalizeUserAgent(string? userAgent)
    {
        return string.IsNullOrWhiteSpace(userAgent) ? null : userAgent.Trim();
    }

    private static string NormalizeKey(string? value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? NormalizeClientId(string? value)
    {
        var normalized = NormalizeOptional(value);
        return normalized is null || normalized.Length <= 80 ? normalized : normalized[..80];
    }

    private static string? NormalizeSourceUrlKey(string? sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(sourceUrl))
        {
            return null;
        }

        var value = sourceUrl.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var absoluteUri))
        {
            value = absoluteUri.PathAndQuery;
        }
        else
        {
            var fragmentIndex = value.IndexOf('#', StringComparison.Ordinal);
            if (fragmentIndex >= 0)
            {
                value = value[..fragmentIndex];
            }
        }

        if (!value.StartsWith("/", StringComparison.Ordinal))
        {
            value = "/" + value.TrimStart('/');
        }

        return value.Length > 512 ? value[..512] : value;
    }

    private static string NormalizeClientKind(string? clientKind)
    {
        var normalized = NormalizeKey(clientKind, "unknown").ToLowerInvariant();
        if (normalized.StartsWith("obs", StringComparison.Ordinal))
        {
            return "obs";
        }

        return normalized switch
        {
            "obs" or "chrome" or "edge" or "firefox" or "other" or "unknown" => normalized,
            _ => "other"
        };
    }

    private static string ClassifyClientKind(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "unknown";
        }

        if (userAgent.Contains("OBS", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("obs-browser", StringComparison.OrdinalIgnoreCase))
        {
            return "obs";
        }

        if (userAgent.Contains("Edg/", StringComparison.OrdinalIgnoreCase))
        {
            return "edge";
        }

        if (userAgent.Contains("Chrome/", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("Chromium/", StringComparison.OrdinalIgnoreCase))
        {
            return "chrome";
        }

        if (userAgent.Contains("Firefox/", StringComparison.OrdinalIgnoreCase))
        {
            return "firefox";
        }

        return "other";
    }

    private static IReadOnlyDictionary<string, long> CopyCounts(Dictionary<string, long> counts)
    {
        return counts
            .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
    }
}

internal sealed record LocalhostOverlaySnapshot(
    bool Enabled,
    int Port,
    string Prefix,
    string Status,
    DateTimeOffset CapturedAtUtc,
    DateTimeOffset? StartAttemptedAtUtc,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? StoppedAtUtc,
    string? LastError,
    DateTimeOffset? LastErrorAtUtc,
    long TotalRequests,
    long SuccessfulRequests,
    long FailedRequests,
    long RequestErrorCount,
    DateTimeOffset? LastRequestAtUtc,
    string? LastRequestMethod,
    string? LastRequestPath,
    string? LastRequestSourceUrl,
    string? LastRequestRoute,
    int? LastRequestStatusCode,
    double? LastRequestDurationMs,
    string? LastRequestError,
    string? LastRequestUserAgent,
    string? LastRequestClientKind,
    double? LastRequestAgeSeconds,
    bool HasRecentRequests,
    IReadOnlyDictionary<string, long> RouteCounts,
    IReadOnlyDictionary<string, long> PathCounts,
    IReadOnlyDictionary<string, long> ClientCounts,
    IReadOnlyDictionary<string, long> RouteClientCounts,
    IReadOnlyDictionary<string, long> PathClientCounts,
    IReadOnlyDictionary<string, long> SourceUrlCounts,
    IReadOnlyDictionary<string, long> SourceUrlClientCounts,
    IReadOnlyDictionary<string, long> PathStatusCodeCounts,
    IReadOnlyDictionary<string, long> StatusCodeCounts,
    IReadOnlyList<LocalhostOverlayRequestSample> RecentRequests,
    DateTimeOffset? LastPageEventAtUtc,
    string? LastPageEventKind,
    string? LastPageEventOverlayId,
    string? LastPageEventClientId,
    string? LastPageEventClientKind,
    string? LastPageEventSourceUrl,
    bool? LastPageEventShouldRender,
    string? LastPageEventStatus,
    string? LastPageEventError,
    IReadOnlyDictionary<string, long> PageEventCounts,
    IReadOnlyDictionary<string, long> PageEventOverlayCounts,
    IReadOnlyDictionary<string, long> PageEventClientCounts,
    IReadOnlyDictionary<string, long> PageEventSourceUrlCounts,
    IReadOnlyDictionary<string, long> PageEventOverlayClientCounts,
    IReadOnlyDictionary<string, long> PageEventClientIdCounts,
    IReadOnlyDictionary<string, long> PageEventSourceUrlClientCounts,
    IReadOnlyList<LocalhostOverlayPageEventSample> RecentPageEvents);

internal sealed record LocalhostOverlayRequestSample(
    DateTimeOffset AtUtc,
    string Method,
    string Path,
    string SourceUrl,
    string Route,
    int StatusCode,
    double DurationMs,
    string ClientKind,
    string? UserAgent,
    string? Error);

internal sealed record LocalhostOverlayPageEvent(
    string Event,
    string OverlayId,
    string? ClientId,
    string? ClientKind,
    bool? ShouldRender,
    string? Status,
    string? Error,
    string? SourceUrl = null);

internal sealed record LocalhostOverlayPageEventSample(
    DateTimeOffset AtUtc,
    string Event,
    string OverlayId,
    string? ClientId,
    string ClientKind,
    string? SourceUrl,
    bool? ShouldRender,
    string? Status,
    string? Error);
