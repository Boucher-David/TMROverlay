using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TmrOverlay.App.Diagnostics.Lan;
using TmrOverlay.App.Events;
using TmrOverlay.App.Overlays.BrowserSources;
using TmrOverlay.App.Overlays.GarageCover;
using TmrOverlay.App.Overlays.InputState;
using TmrOverlay.App.Overlays.PitWall;
using TmrOverlay.App.Overlays.Relative;
using TmrOverlay.App.Overlays.Standings;
using TmrOverlay.App.Overlays.StreamChat;
using TmrOverlay.App.Overlays.TrackMap;
using TmrOverlay.App.Performance;
using TmrOverlay.App.Settings;
using TmrOverlay.App.Telemetry;
using TmrOverlay.App.TrackMaps;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Localhost;

internal sealed class LocalhostOverlayHostedService : IHostedService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly LocalhostOverlayOptions _options;
    private readonly ILiveTelemetrySource _liveTelemetrySource;
    private readonly TrackMapStore _trackMapStore;
    private readonly AppSettingsStore _settingsStore;
    private readonly BrowserOverlayModelFactory _browserModelFactory;
    private readonly LocalhostOverlayState _state;
    private readonly AppEventRecorder _events;
    private readonly AppPerformanceState _performanceState;
    private readonly ILogger<LocalhostOverlayHostedService> _logger;
    private readonly LanTelemetryShare? _lanTelemetryShare;
    private readonly TelemetryCaptureState? _captureState;
    private readonly LocalhostSnapshotResponseCache _snapshotResponseCache = new(JsonOptions);
    private readonly object _requestTasksSync = new();
    private readonly HashSet<Task> _requestTasks = [];
    private CancellationTokenSource? _cancellation;
    private HttpListener? _listener;
    private Task? _listenerTask;

    public LocalhostOverlayHostedService(
        LocalhostOverlayOptions options,
        ILiveTelemetrySource liveTelemetrySource,
        TrackMapStore trackMapStore,
        AppSettingsStore settingsStore,
        BrowserOverlayModelFactory browserModelFactory,
        LocalhostOverlayState state,
        AppEventRecorder events,
        AppPerformanceState performanceState,
        ILogger<LocalhostOverlayHostedService> logger,
        LanTelemetryShare? lanTelemetryShare = null,
        TelemetryCaptureState? captureState = null)
    {
        _options = options;
        _liveTelemetrySource = liveTelemetrySource;
        _trackMapStore = trackMapStore;
        _settingsStore = settingsStore;
        _browserModelFactory = browserModelFactory;
        _state = state;
        _events = events;
        _performanceState = performanceState;
        _logger = logger;
        _lanTelemetryShare = lanTelemetryShare;
        _captureState = captureState;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            _state.RecordDisabled();
            _events.Record("localhost_overlay_disabled", new Dictionary<string, string?>
            {
                ["prefix"] = _options.Prefix,
                ["port"] = _options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
            });
            return Task.CompletedTask;
        }

        _state.RecordStartAttempted();
        try
        {
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _listener = new HttpListener();
            _listener.Prefixes.Add(_options.Prefix);
            _listener.Start();
            _listenerTask = Task.Run(() => ListenAsync(_cancellation.Token), CancellationToken.None);
            _state.RecordStarted();
            _events.Record("localhost_overlay_started", new Dictionary<string, string?>
            {
                ["prefix"] = _options.Prefix,
                ["port"] = _options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
            });
            _logger.LogInformation("Localhost overlays listening on {Prefix}.", _options.Prefix);
        }
        catch (Exception exception)
        {
            _listener?.Close();
            _listener = null;
            _state.RecordStartFailed(exception);
            _events.Record("localhost_overlay_start_failed", new Dictionary<string, string?>
            {
                ["prefix"] = _options.Prefix,
                ["port"] = _options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["error"] = exception.Message
            });
            _logger.LogWarning(
                exception,
                "Localhost overlays could not listen on {Prefix}. The app will continue without localhost browser overlays.",
                _options.Prefix);
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _cancellation?.Cancel();
        _listener?.Stop();
        _listener?.Close();

        if (_listenerTask is not null)
        {
            try
            {
                await _listenerTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or HttpListenerException or ObjectDisposedException)
            {
                // Expected while the host is shutting down the listener.
            }
        }

        // A response can reach the client before its request task has run its
        // final diagnostics/event bookkeeping. Wait for those tasks before
        // reporting the service stopped so callers may safely dispose the
        // storage root immediately after StopAsync returns.
        await WaitForRequestTasksAsync(cancellationToken).ConfigureAwait(false);

        _state.RecordStopped();
        if (_options.Enabled)
        {
            _events.Record("localhost_overlay_stopped", new Dictionary<string, string?>
            {
                ["prefix"] = _options.Prefix,
                ["port"] = _options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
            });
        }
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _listener?.IsListening == true)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or HttpListenerException or ObjectDisposedException)
            {
                break;
            }

            TrackRequestTask(context, cancellationToken);
        }
    }

    private void TrackRequestTask(HttpListenerContext context, CancellationToken cancellationToken)
    {
        Task requestTask;
        lock (_requestTasksSync)
        {
            requestTask = Task.Run(() => RunRequestAsync(context, cancellationToken), CancellationToken.None);
            _requestTasks.Add(requestTask);
        }

        _ = requestTask.ContinueWith(
            completed =>
            {
                lock (_requestTasksSync)
                {
                    _requestTasks.Remove(completed);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task WaitForRequestTasksAsync(CancellationToken cancellationToken)
    {
        Task[] requestTasks;
        lock (_requestTasksSync)
        {
            requestTasks = [.. _requestTasks];
        }

        if (requestTasks.Length == 0)
        {
            return;
        }

        try
        {
            await Task.WhenAll(requestTasks).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Host shutdown may impose a cancellation deadline. Request tasks
            // still receive the service cancellation above and will complete
            // their own response/event cleanup as promptly as possible.
        }
    }

    private async Task RunRequestAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        try
        {
            await HandleRequestAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Unhandled localhost overlay request task failure.");
            _events.Record("localhost_overlay_request_task_failed", new Dictionary<string, string?>
            {
                ["error"] = exception.Message
            });
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var route = "unknown";
        var requestMethod = SafeRequestMethod(context.Request);
        var requestPath = SafeRequestPath(context.Request);
        var requestSourceUrl = SafeRequestSourceUrl(context.Request);
        var requestUserAgent = SafeRequestUserAgent(context.Request);
        var statusCode = (int)HttpStatusCode.InternalServerError;
        Exception? requestException = null;
        try
        {
            if (string.Equals(requestPath.TrimEnd('/'), "/api/pit-wall/setup", StringComparison.OrdinalIgnoreCase))
            {
                route = "pit_wall_setup";
                statusCode = (int)await HandlePitWallSetupAsync(context, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (string.Equals(requestPath.TrimEnd('/'), "/api/pit-wall/diagnostics", StringComparison.OrdinalIgnoreCase))
            {
                route = "pit_wall_diagnostics";
                statusCode = (int)await HandlePitWallDiagnosticsAsync(context, cancellationToken).ConfigureAwait(false);
                return;
            }

            AddCorsHeaders(context.Response);
            if (string.Equals(requestMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                route = "options";
                context.Response.StatusCode = (int)HttpStatusCode.NoContent;
                statusCode = context.Response.StatusCode;
                context.Response.Close();
                return;
            }

            if (!string.Equals(requestMethod, "GET", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(requestMethod, "POST", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(requestPath.TrimEnd('/'), "/api/browser-source-event", StringComparison.OrdinalIgnoreCase))
                {
                    route = "method_not_allowed";
                    await WriteJsonAsync(context.Response, HttpStatusCode.MethodNotAllowed, new
                    {
                        error = "method_not_allowed"
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.MethodNotAllowed;
                    return;
                }
            }

            var path = requestPath.TrimEnd('/');
            if (string.Equals(path, "/api/browser-source-event", StringComparison.OrdinalIgnoreCase))
            {
                route = "browser_source_event";
                if (!string.Equals(requestMethod, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteJsonAsync(context.Response, HttpStatusCode.MethodNotAllowed, new
                    {
                        error = "method_not_allowed"
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.MethodNotAllowed;
                    return;
                }

                var pageEvent = await ReadJsonBodyAsync<LocalhostOverlayPageEvent>(context.Request, cancellationToken).ConfigureAwait(false);
                if (pageEvent is null)
                {
                    await WriteJsonAsync(context.Response, HttpStatusCode.BadRequest, new
                    {
                        error = "invalid_browser_source_event"
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.BadRequest;
                    return;
                }

                _state.RecordPageEvent(pageEvent);
                await WriteJsonAsync(context.Response, HttpStatusCode.OK, new
                {
                    ok = true
                }, cancellationToken).ConfigureAwait(false);
                statusCode = (int)HttpStatusCode.OK;
                return;
            }

            if (TryGetOverlayModelId(path, out var overlayModelId))
            {
                route = "overlay_model";
                if (!BrowserOverlayCatalog.TryGetPageByOverlayId(overlayModelId, out var overlayPage))
                {
                    await WriteJsonAsync(context.Response, HttpStatusCode.NotFound, new
                    {
                        error = "overlay_model_not_found"
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.NotFound;
                    return;
                }

                var requestedPanels = overlayPage.Id == PitWallBrowserSource.Id
                    ? PitWallBrowserSource.RequestedPanels(context.Request.QueryString[PitWallBrowserSource.PanelsQuery])
                    : [];
                var modelSnapshot = !overlayPage.RequiresTelemetry
                    ? LiveTelemetrySnapshot.Empty
                    : overlayPage.Id == "input-state" || requestedPanels.Any(panel => panel.OverlayId == "input-state")
                        ? _liveTelemetrySource.SnapshotWithInputTrace()
                        : _liveTelemetrySource.Snapshot();
                var modelSettings = _settingsStore.Load();
                var now = DateTimeOffset.UtcNow;
                var panelId = context.Request.QueryString[PitWallBrowserSource.PanelQuery];
                var built = panelId is null
                    ? _browserModelFactory.TryBuild(overlayModelId, modelSnapshot, modelSettings, now, out var modelResponse)
                    : _browserModelFactory.TryBuildPitWallPanel(panelId, overlayModelId, modelSnapshot, modelSettings, now, out modelResponse);
                if (built)
                {
                    if (modelResponse.Model.PitWall is { CompetitorStrategy: not null } pitWall
                        && int.TryParse(context.Request.QueryString["competitorCar"], out var competitorCar))
                    {
                        _ = int.TryParse(context.Request.QueryString["competitorPage"], out var historyPage);
                        modelResponse = modelResponse with { Model = modelResponse.Model with { PitWall = pitWall with
                        {
                            CompetitorStrategy = PitWallCompetitorStrategy.From(modelSnapshot.CompetitorStints, competitorCar, historyPage)
                        } } };
                    }
                    object response = modelResponse;
                    var workspaceClient = overlayPage.Id == PitWallBrowserSource.Id
                        ? PitWallClientId(context.Request) : null;
                    if (requestedPanels.Count > 0 || workspaceClient is not null)
                    {
                        var panels = new Dictionary<string, BrowserOverlayDisplayModel>(StringComparer.Ordinal);
                        var panelErrors = new Dictionary<string, string>(StringComparer.Ordinal);
                        foreach (var panel in requestedPanels)
                        {
                            try
                            {
                                if (_browserModelFactory.TryBuildPitWallPanel(panel.Id, panel.OverlayId!, modelSnapshot,
                                    modelSettings, now, out var panelResponse))
                                {
                                    panels.Add(panel.Id, panelResponse.Model);
                                }
                            }
                            catch (Exception exception)
                            {
                                panelErrors.Add(panel.Id, exception.GetType().Name);
                            }
                        }

                        var captureDiagnostics = workspaceClient is not null && _lanTelemetryShare?.Url is not null;
                        if (captureDiagnostics)
                        {
                            _state.PitWall.RecordBatch(workspaceClient!, new PitWallServedBatch(
                                modelResponse.GeneratedAtUtc, modelSnapshot.Sequence, modelSnapshot.LatestSample?.SessionTick,
                                modelResponse.Model, panels, panelErrors));
                        }
                        response = new { modelResponse.GeneratedAtUtc, modelResponse.Model, Panels = panels,
                            PanelErrors = panelErrors, TelemetrySequence = modelSnapshot.Sequence,
                            CaptureDiagnostics = captureDiagnostics };
                    }

                    await WriteJsonAsync(context.Response, HttpStatusCode.OK, response, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    return;
                }

                await WriteJsonAsync(context.Response, HttpStatusCode.NotFound, new
                {
                    error = "overlay_model_not_found"
                }, cancellationToken).ConfigureAwait(false);
                statusCode = (int)HttpStatusCode.NotFound;
                return;
            }

            switch (path)
            {
                case "":
                case "/":
                    route = "index";
                    await WriteHtmlAsync(
                        context.Response,
                        HttpStatusCode.OK,
                        BrowserOverlayPageRenderer.RenderIndex(_options.Port),
                        cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/health":
                    route = "health";
                    await WriteJsonAsync(context.Response, HttpStatusCode.OK, new
                    {
                        ok = true,
                        service = "tmr-localhost-overlays",
                        routes = BrowserOverlayPageRenderer.PublicRoutes,
                        generatedAtUtc = DateTimeOffset.UtcNow
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/api/snapshot":
                case "/snapshot":
                    route = "snapshot";
                    var live = _liveTelemetrySource.Snapshot();
                    await WriteBytesAsync(
                        context.Response,
                        HttpStatusCode.OK,
                        "application/json; charset=utf-8",
                        _snapshotResponseCache.GetOrCreate(live, DateTimeOffset.UtcNow),
                        cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/api/track-map":
                    route = "track_map";
                    var snapshot = _liveTelemetrySource.Snapshot();
                    var trackMapSettings = ReadTrackMapSettings(snapshot);
                    await WriteJsonAsync(context.Response, HttpStatusCode.OK, new
                    {
                        generatedAtUtc = DateTimeOffset.UtcNow,
                        trackMap = _trackMapStore.TryReadBest(
                            snapshot.Context.Track,
                            includeUserMaps: trackMapSettings.IncludeUserMaps),
                        trackMapSettings = new
                        {
                            mode = trackMapSettings.Mode,
                            internalOpacity = trackMapSettings.InternalOpacity,
                            showSectorBoundaries = trackMapSettings.ShowSectorBoundaries
                        }
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/api/stream-chat":
                    route = "stream_chat";
                    await WriteJsonAsync(context.Response, HttpStatusCode.OK, new
                    {
                        generatedAtUtc = DateTimeOffset.UtcNow,
                        streamChat = StreamChatOverlayViewModel.BrowserSettingsFrom(_settingsStore.Load())
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/api/standings":
                    route = "standings_settings";
                    await WriteJsonAsync(context.Response, HttpStatusCode.OK, new
                    {
                        generatedAtUtc = DateTimeOffset.UtcNow,
                        standingsSettings = ReadStandingsSettings()
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/api/relative":
                    route = "relative_settings";
                    var relativeSnapshot = _liveTelemetrySource.Snapshot();
                    await WriteJsonAsync(context.Response, HttpStatusCode.OK, new
                    {
                        generatedAtUtc = DateTimeOffset.UtcNow,
                        relativeSettings = ReadRelativeSettings(relativeSnapshot)
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/api/input-state":
                    route = "input_state_settings";
                    var inputSnapshot = _liveTelemetrySource.Snapshot();
                    await WriteJsonAsync(context.Response, HttpStatusCode.OK, new
                    {
                        generatedAtUtc = DateTimeOffset.UtcNow,
                        inputStateSettings = ReadInputStateSettings(inputSnapshot)
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/api/garage-cover":
                    route = "garage_cover_settings";
                    await WriteJsonAsync(context.Response, HttpStatusCode.OK, new
                    {
                        generatedAtUtc = DateTimeOffset.UtcNow,
                        garageCover = ReadGarageCoverSettings()
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/api/garage-cover/image":
                    route = "garage_cover_image";
                    var imagePath = ReadGarageCoverImagePath();
                    if (imagePath is null)
                    {
                        await WriteJsonAsync(context.Response, HttpStatusCode.NotFound, new
                        {
                            error = "garage_cover_image_not_found"
                        }, cancellationToken).ConfigureAwait(false);
                        statusCode = (int)HttpStatusCode.NotFound;
                        break;
                    }

                    await WriteFileAsync(
                        context.Response,
                        HttpStatusCode.OK,
                        GarageCoverImageContentType(imagePath),
                        imagePath,
                        cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                case "/api/garage-cover/default-image":
                    route = "garage_cover_default_image";
                    var defaultImagePath = GarageCoverImageStore.ResolveDefaultImagePath();
                    if (defaultImagePath is null)
                    {
                        await WriteJsonAsync(context.Response, HttpStatusCode.NotFound, new
                        {
                            error = "garage_cover_default_image_not_found"
                        }, cancellationToken).ConfigureAwait(false);
                        statusCode = (int)HttpStatusCode.NotFound;
                        break;
                    }

                    await WriteFileAsync(
                        context.Response,
                        HttpStatusCode.OK,
                        GarageCoverImageContentType(defaultImagePath),
                        defaultImagePath,
                        cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.OK;
                    break;

                default:
                    if (BrowserOverlayPageRenderer.TryRender(path, out var html))
                    {
                        route = "overlay_page";
                        await WriteHtmlAsync(context.Response, HttpStatusCode.OK, html, cancellationToken).ConfigureAwait(false);
                        statusCode = (int)HttpStatusCode.OK;
                        break;
                    }

                    route = "not_found";
                    await WriteJsonAsync(context.Response, HttpStatusCode.NotFound, new
                    {
                        error = "not_found"
                    }, cancellationToken).ConfigureAwait(false);
                    statusCode = (int)HttpStatusCode.NotFound;
                    break;
            }
        }
        catch (Exception exception)
        {
            requestException = exception;
            _logger.LogWarning(exception, "Localhost overlay request failed.");
            _events.Record("localhost_overlay_request_failed", new Dictionary<string, string?>
            {
                ["route"] = route,
                ["method"] = requestMethod,
                ["path"] = requestPath,
                ["error"] = exception.Message
            });
            try
            {
                await WriteJsonAsync(context.Response, HttpStatusCode.InternalServerError, new
                {
                    error = "localhost_overlay_error"
                }, CancellationToken.None).ConfigureAwait(false);
                statusCode = (int)HttpStatusCode.InternalServerError;
            }
            catch
            {
                // The client may have disconnected while the service was writing the response.
            }
        }
        finally
        {
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            _state.RecordRequest(
                route,
                requestMethod,
                requestPath,
                statusCode,
                elapsed,
                userAgent: requestUserAgent,
                exception: requestException,
                sourceUrl: requestSourceUrl);
            _performanceState.RecordOperation(AppPerformanceMetricIds.LocalhostRequest, elapsed, requestException is null && statusCode < 500);
            _performanceState.RecordLocalhostRequest(route, statusCode, elapsed, requestException is null && statusCode < 500);
        }
    }

    private static string SafeRequestMethod(HttpListenerRequest request)
    {
        try
        {
            return string.IsNullOrWhiteSpace(request.HttpMethod) ? "unknown" : request.HttpMethod;
        }
        catch (Exception exception) when (exception is ObjectDisposedException or HttpListenerException)
        {
            return "unknown";
        }
    }

    private static string SafeRequestPath(HttpListenerRequest request)
    {
        try
        {
            return request.Url?.AbsolutePath ?? string.Empty;
        }
        catch (Exception exception) when (exception is ObjectDisposedException or HttpListenerException)
        {
            return string.Empty;
        }
    }

    private static string SafeRequestSourceUrl(HttpListenerRequest request)
    {
        try
        {
            return request.RawUrl ?? request.Url?.PathAndQuery ?? string.Empty;
        }
        catch (Exception exception) when (exception is ObjectDisposedException or HttpListenerException)
        {
            return string.Empty;
        }
    }

    private static string? SafeRequestUserAgent(HttpListenerRequest request)
    {
        try
        {
            return request.UserAgent;
        }
        catch (Exception exception) when (exception is ObjectDisposedException or HttpListenerException)
        {
            return null;
        }
    }

    private TrackMapBrowserSettings ReadTrackMapSettings(LiveTelemetrySnapshot snapshot)
    {
        try
        {
            return TrackMapBrowserSettings.From(
                _settingsStore.Load(),
                OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to read track map settings for localhost map lookup. Defaulting to include user maps.");
            return TrackMapBrowserSettings.Default;
        }
    }

    private StandingsBrowserSettings ReadStandingsSettings()
    {
        try
        {
            return StandingsBrowserSettings.From(_settingsStore.Load());
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to read standings settings for localhost browser source.");
            return StandingsBrowserSettings.Default;
        }
    }

    private RelativeBrowserSettings ReadRelativeSettings(LiveTelemetrySnapshot snapshot)
    {
        try
        {
            return RelativeBrowserSettings.From(
                _settingsStore.Load(),
                OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to read relative settings for localhost browser source.");
            return RelativeBrowserSettings.Default;
        }
    }

    private InputStateBrowserSettings ReadInputStateSettings(LiveTelemetrySnapshot snapshot)
    {
        try
        {
            return InputStateBrowserSettings.From(
                _settingsStore.Load(),
                OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to read input-state settings for localhost browser source.");
            return InputStateBrowserSettings.Default;
        }
    }

    private GarageCoverBrowserSettingsSnapshot ReadGarageCoverSettings()
    {
        try
        {
            return GarageCoverBrowserSettings.From(_settingsStore.Load());
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to read garage cover settings for localhost browser source.");
            return new GarageCoverBrowserSettingsSnapshot(
                HasImage: false,
                ImageVersion: null,
                ImageStatus: "settings_unavailable",
                FallbackReason: "settings_unavailable",
                PreviewVisible: false,
                PreviewUntilUtc: null,
                ImageFileName: null,
                ImageExtension: null,
                ImageLength: null,
                ImageLastWriteTimeUtc: null);
        }
    }

    private string? ReadGarageCoverImagePath()
    {
        try
        {
            var settings = _settingsStore.Load();
            var overlay = settings.GetOrAddOverlay(
                GarageCoverOverlayDefinition.Definition.Id,
                GarageCoverOverlayDefinition.Definition.DefaultWidth,
                GarageCoverOverlayDefinition.Definition.DefaultHeight,
                defaultEnabled: false);
            var imagePath = overlay.GetStringOption(TmrOverlay.Core.Overlays.OverlayOptionKeys.GarageCoverImagePath);
            return GarageCoverImageStore.GetSupportedImageInfo(imagePath) is null ? null : imagePath;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to read garage cover image for localhost browser source.");
            return null;
        }
    }

    private static string GarageCoverImageContentType(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            _ => "image/png"
        };
    }

    private static bool TryGetOverlayModelId(string path, out string overlayId)
    {
        const string prefix = "/api/overlay-model/";
        if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            overlayId = path[prefix.Length..];
            return !string.IsNullOrWhiteSpace(overlayId)
                && overlayId.IndexOf('/', StringComparison.Ordinal) < 0;
        }

        overlayId = string.Empty;
        return false;
    }

    private static void AddCorsHeaders(HttpListenerResponse response)
    {
        response.Headers["Access-Control-Allow-Origin"] = "*";
        response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
        response.Headers["Access-Control-Allow-Headers"] = "Content-Type";
    }

    private static async Task WriteJsonAsync(
        HttpListenerResponse response,
        HttpStatusCode statusCode,
        object payload,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await WriteBytesAsync(response, statusCode, "application/json; charset=utf-8", json, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteHtmlAsync(
        HttpListenerResponse response,
        HttpStatusCode statusCode,
        string html,
        CancellationToken cancellationToken)
    {
        await WriteBytesAsync(response, statusCode, "text/html; charset=utf-8", html, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteFileAsync(
        HttpListenerResponse response,
        HttpStatusCode statusCode,
        string contentType,
        string path,
        CancellationToken cancellationToken)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        await WriteBytesAsync(response, statusCode, contentType, bytes, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteBytesAsync(
        HttpListenerResponse response,
        HttpStatusCode statusCode,
        string contentType,
        string content,
        CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        await WriteBytesAsync(response, statusCode, contentType, bytes, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteBytesAsync(
        HttpListenerResponse response,
        HttpStatusCode statusCode,
        string contentType,
        byte[] bytes,
        CancellationToken cancellationToken)
    {
        response.StatusCode = (int)statusCode;
        response.ContentType = contentType;
        response.ContentLength64 = bytes.Length;
        AddNoCacheHeaders(response);
        await response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        response.Close();
    }

    private static void AddNoCacheHeaders(HttpListenerResponse response)
    {
        response.Headers["Cache-Control"] = "no-store, no-cache, max-age=0";
        response.Headers["Pragma"] = "no-cache";
        response.Headers["Expires"] = "0";
    }

    private async Task<HttpStatusCode> HandlePitWallSetupAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!IsLocalPitWallRequest(request))
        {
            await WriteJsonAsync(context.Response, HttpStatusCode.Forbidden, new { error = "Open Pit Wall on the Windows computer." }, cancellationToken).ConfigureAwait(false);
            return HttpStatusCode.Forbidden;
        }

        var status = HttpStatusCode.OK;
        string? error = null;
        if (request.HttpMethod == "POST")
        {
            var change = request.ContentLength64 is > 0 and <= 2048
                && request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true
                    ? await ReadJsonBodyAsync<PitWallSetupChange>(request, cancellationToken).ConfigureAwait(false)
                    : null;
            if (change is null || change.UnitSystem is not (null or "Metric" or "Imperial"))
            {
                status = HttpStatusCode.BadRequest;
                error = "Invalid setup change.";
            }
            else
            {
                if (change.UnitSystem is { } unitSystem)
                {
                    _settingsStore.SetUnitSystem(unitSystem);
                }
                if (change.LanSharing is { } enabled)
                {
                    error = _lanTelemetryShare is null
                        ? "LAN sharing is unavailable."
                        : await _lanTelemetryShare.SetEnabledAsync(enabled).ConfigureAwait(false);
                    if (error is null && enabled)
                    {
                        _captureState?.SetRawCaptureEnabled(true);
                    }
                }
                if (error is null && change.RawCapture is { } capture && _captureState?.SetRawCaptureEnabled(capture) != true)
                {
                    error = "Raw capture cannot be changed during the current collection.";
                }
                if (error is not null) status = HttpStatusCode.Conflict;
            }
        }
        else if (request.HttpMethod != "GET")
        {
            status = HttpStatusCode.MethodNotAllowed;
            error = "Method unavailable.";
        }

        context.Response.Headers["Cache-Control"] = "no-store";
        await WriteJsonAsync(context.Response, status, new
        {
            unitSystem = _settingsStore.Load().General.UnitSystem,
            rawCapture = _captureState?.IsRawCaptureEnabled(),
            lanSharingAvailable = _lanTelemetryShare is not null,
            lanUrl = _lanTelemetryShare?.Url,
            error
        }, cancellationToken).ConfigureAwait(false);
        return status;
    }

    private async Task<HttpStatusCode> HandlePitWallDiagnosticsAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        var clientId = PitWallClientId(request);
        var status = request.HttpMethod != "POST" ? HttpStatusCode.MethodNotAllowed
            : clientId is null || _lanTelemetryShare?.Url is null ? HttpStatusCode.Forbidden : HttpStatusCode.BadRequest;
        if (status == HttpStatusCode.BadRequest && request.ContentLength64 is > 0 and <= 16384
            && request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true
            && await ReadJsonBodyAsync<PitWallBrowserReport>(request, cancellationToken).ConfigureAwait(false) is { } report
            && _state.PitWall.TryRecordReport(clientId!, report, DateTimeOffset.UtcNow))
        {
            status = HttpStatusCode.OK;
        }

        await WriteJsonAsync(context.Response, status, new { ok = status == HttpStatusCode.OK }, cancellationToken).ConfigureAwait(false);
        return status;
    }

    private static bool IsLocalPitWallRequest(HttpListenerRequest request)
    {
        var origin = request.Headers["Origin"];
        return request.IsLocal && request.Headers["X-TMR-Workspace"] == "pit-wall"
            && (origin is null || string.Equals(origin, request.Url?.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase));
    }

    private static string? PitWallClientId(HttpListenerRequest request) =>
        IsLocalPitWallRequest(request) && request.Headers["X-TMR-Client"] is { Length: > 0 and <= 80 } id
            && id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_') ? id : null;

    private sealed record PitWallSetupChange(string? UnitSystem, bool? RawCapture, bool? LanSharing);

    private static async Task<T?> ReadJsonBodyAsync<T>(
        HttpListenerRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(request.InputStream, JsonOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}

internal sealed class LocalhostSnapshotResponseCache
{
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly object _sync = new();
    private long? _sequence;
    private byte[]? _bytes;

    public LocalhostSnapshotResponseCache(JsonSerializerOptions jsonOptions)
    {
        _jsonOptions = jsonOptions;
    }

    public byte[] GetOrCreate(LiveTelemetrySnapshot live, DateTimeOffset generatedAtUtc)
    {
        lock (_sync)
        {
            if (_sequence == live.Sequence && _bytes is not null)
            {
                return _bytes;
            }

            _sequence = live.Sequence;
            _bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                generatedAtUtc,
                live
            }, _jsonOptions));
            return _bytes;
        }
    }
}
