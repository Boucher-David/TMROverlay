using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TmrOverlay.App.Diagnostics;
using TmrOverlay.App.Localhost;
using TmrOverlay.App.Overlays.BrowserSources;
using TmrOverlay.App.Performance;
using TmrOverlay.App.Replay;
using TmrOverlay.App.Settings;
using TmrOverlay.App.Telemetry;
using TmrOverlay.Core.AppInfo;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Diagnostics.Lan;

internal sealed class LanTelemetryShare(
    ILiveTelemetrySource telemetry,
    TelemetryCaptureState captureState,
    BrowserOverlayModelFactory models,
    AppSettingsStore settings,
    AppPerformanceState performance,
    LiveOverlayWindowCaptureStore windows,
    OverlayFailureLogProvider overlayFailures,
    ILogger<LanTelemetryShare> logger,
    Func<IPAddress?>? findListenAddress = null,
    LanPostSessionArtifacts? postSession = null,
    LocalhostOverlayState? localhost = null) : IHostedService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private static readonly Regex SessionSnapshot = new(@"\Asession-info/session-[0-9]+\.yaml\z", RegexOptions.CultureInvariant);
    private readonly ILiveTelemetrySource _telemetry = telemetry;
    private readonly TelemetryCaptureState _captureState = captureState;
    private readonly BrowserOverlayModelFactory _models = models;
    private readonly AppSettingsStore _settings = settings;
    private readonly AppPerformanceState _performance = performance;
    private readonly LiveOverlayWindowCaptureStore _windows = windows;
    private readonly OverlayFailureLogProvider _overlayFailures = overlayFailures;
    private readonly PitWallCapture? _pitWall = localhost?.PitWall;
    private readonly SettingsInputTrace _settingsInput = new();
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private WebApplication? _server;
    private bool _stopping;
    private string? _url;

    public string? Url => Volatile.Read(ref _url);

    internal SettingsInputTrace? ActiveSettingsInputTrace => Url is null ? null : _settingsInput;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _stopping = true;
            await StopServerAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async Task<string?> SetEnabledAsync(bool enabled)
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!enabled)
            {
                await StopServerAsync().ConfigureAwait(false);
                return null;
            }
            if (_stopping || _server is not null)
            {
                return null;
            }

            var address = findListenAddress is null ? FindLanAddress() : findListenAddress();
            if (address is null)
            {
                return "No private IPv4 Ethernet or Wi-Fi address was found.";
            }

            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var authorization = Encoding.ASCII.GetBytes($"Bearer {token}");
            _settingsInput.Reset();
            _pitWall?.Reset();
            var feed = new Feed(this);
            var builder = WebApplication.CreateSlimBuilder();
            builder.Configuration.Sources.Clear();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.AddServerHeader = false;
                options.Limits.MaxConcurrentConnections = 8;
                options.Listen(address, 0);
            });
            var server = builder.Build();
            server.Run(context => DispatchAsync(context, authorization, feed, postSession));
            try
            {
                await server.StartAsync().ConfigureAwait(false);
                var addressWithPort = server.Urls.Single();
                _server = server;
                Volatile.Write(ref _url, $"{addressWithPort}/#{token}");
                return null;
            }
            catch
            {
                await server.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not change LAN telemetry sharing state.");
            return "Could not change LAN telemetry sharing. See the application log.";
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private async Task StopServerAsync()
    {
        var server = _server;
        _server = null;
        Volatile.Write(ref _url, null);
        if (server is null)
        {
            return;
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await server.StopAsync(deadline.Token).ConfigureAwait(false);
        }
        finally
        {
            await server.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static IPAddress? FindLanAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up
            && adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
        .Select(adapter => adapter.GetIPProperties())
        .OrderByDescending(properties => properties.GatewayAddresses.Any(gateway => gateway.Address.AddressFamily == AddressFamily.InterNetwork))
        .SelectMany(properties => properties.UnicastAddresses)
        .Select(unicast => unicast.Address)
        .FirstOrDefault(address => IsPrivateIpv4(address));

    private static bool IsPrivateIpv4(IPAddress address) => address.GetAddressBytes() is
        [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    private static async Task DispatchAsync(
        HttpContext context, byte[] authorization, Feed feed, LanPostSessionArtifacts? postSession)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; img-src blob:; frame-ancestors 'none'";

        if (!HttpMethods.IsGet(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        var path = context.Request.Path;
        IResult response;
        if (path == "/")
        {
            response = Results.Content(LanTelemetryPage.Html, "text/html; charset=utf-8");
        }
        else if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString()), authorization))
        {
            response = Results.Unauthorized();
        }
        else if (path == "/api/live")
        {
            response = Results.Bytes(feed.Live(), "application/json");
        }
        else if (path == "/api/settings-input")
        {
            response = Results.Json(feed.SettingsInput(), JsonOptions);
        }
        else if (path.StartsWithSegments("/api/raw", out var file))
        {
            response = feed.RawFile(file.Value?.TrimStart('/') ?? string.Empty, context.Response);
        }
        else if (path.StartsWithSegments("/api/windows", out var crop))
        {
            response = feed.WindowCrop(crop.Value?.TrimStart('/') ?? string.Empty);
        }
        else if (postSession is not null && path == "/api/results")
        {
            response = postSession.List();
        }
        else if (postSession is not null && path.StartsWithSegments("/api/results", out var artifact))
        {
            response = postSession.Download(artifact.Value?.TrimStart('/') ?? string.Empty, context.Response);
        }
        else
        {
            response = Results.NotFound();
        }
        await response.ExecuteAsync(context).ConfigureAwait(false);
    }

    private sealed class Feed(LanTelemetryShare owner)
    {
        private readonly object _sync = new();
        private string? _captureDirectory;
        private byte[]? _snapshot;
        private DateTimeOffset _refreshAt;
        private AppPerformanceSnapshot? _performance;
        private DateTimeOffset _performanceRefreshAt;

        public SettingsInputTraceSnapshot SettingsInput() => owner._settingsInput.Snapshot();

        public byte[] Live()
        {
            lock (_sync)
            {
                var now = DateTimeOffset.UtcNow;
                if (_snapshot is not null && now < _refreshAt)
                {
                    return _snapshot;
                }

                var started = Stopwatch.GetTimestamp();
                var succeeded = false;
                try
                {
                    _snapshot = BuildSnapshot(now);
                    _refreshAt = DateTimeOffset.UtcNow.AddMilliseconds(500);
                    succeeded = true;
                    return _snapshot;
                }
                finally
                {
                    owner._performance.RecordOperation(AppPerformanceMetricIds.LanTelemetrySnapshot, started, succeeded);
                }
            }
        }

        private byte[] BuildSnapshot(DateTimeOffset now)
        {
            var live = owner._telemetry.SnapshotWithInputTrace();
            var capture = owner._captureState.Snapshot();
            _captureDirectory = capture.CurrentCaptureDirectory ?? _captureDirectory;
            var raw = ReadRaw(_captureDirectory);
            var currentSettings = owner._settings.Load();
            var overlayModels = new Dictionary<string, BrowserOverlayModelResponse>();
            var overlayErrors = new Dictionary<string, string>();
            foreach (var page in BrowserOverlayCatalog.Pages)
            {
                try
                {
                    var source = page.RequiresTelemetry ? live : LiveTelemetrySnapshot.Empty;
                    if (owner._models.TryBuild(page.Id, source, currentSettings, now, out var model))
                    {
                        overlayModels[page.Id] = model;
                    }
                }
                catch (Exception exception)
                {
                    overlayErrors[page.Id] = exception.GetType().Name;
                }
            }

            return JsonSerializer.SerializeToUtf8Bytes(new
            {
                generatedAtUtc = now,
                raw,
                live,
                overlayModels,
                pitWallWorkspaces = owner._pitWall?.Snapshot(now) ?? [],
                diagnostics = new
                {
                    version = AppVersionInfo.Current.InformationalVersion,
                    capture.IsConnected,
                    capture.RawCaptureEnabled,
                    capture.RawCaptureActive,
                    capture.WrittenFrameCount,
                    capture.DroppedFrameCount,
                    capture.LastFrameCapturedAtUtc,
                    overlayErrors,
                    recentOverlayFailures = owner._overlayFailures.Snapshot(),
                    settingsInput = SettingsInput(),
                    performance = ReadPerformance(now),
                    windows = owner._windows.Snapshot()
                }
            }, JsonOptions);
        }

        private AppPerformanceSnapshot ReadPerformance(DateTimeOffset now)
        {
            if (_performance is null || now >= _performanceRefreshAt)
            {
                _performance = owner._performance.Snapshot();
                _performanceRefreshAt = now.AddSeconds(2);
            }
            return _performance;
        }

        public IResult WindowCrop(string overlayId)
        {
            if (!owner._windows.Options.CaptureScreenshots)
            {
                return Results.NotFound();
            }

            var window = owner._windows.Snapshot().Overlays.FirstOrDefault(
                state => string.Equals(state.OverlayId, overlayId, StringComparison.Ordinal));
            if (window?.ScreenshotPath is not { } fileName)
            {
                return Results.NotFound();
            }

            try
            {
                var stream = new FileStream(Path.Combine(owner._windows.CaptureRoot, fileName),
                    FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return Results.File(stream, "image/png");
            }
            catch (IOException)
            {
                return Results.NotFound();
            }
        }

        public IResult RawFile(string relative, HttpResponse response)
        {
            if (relative is not ("telemetry.bin" or "capture-manifest.json" or "telemetry-schema.json" or "latest-session.yaml")
                && !SessionSnapshot.IsMatch(relative))
            {
                return Results.NotFound();
            }
            lock (_sync)
            {
                _captureDirectory = owner._captureState.Snapshot().CurrentCaptureDirectory ?? _captureDirectory;
                if (_captureDirectory is null)
                {
                    return Results.NotFound();
                }
                try
                {
                    var source = new FileStream(Path.Combine(_captureDirectory, relative), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    try
                    {
                        var length = relative == "telemetry.bin"
                            ? RawCaptureReplayReader.GetCompleteFileLength(source)
                            : source.Length;
                        source.Position = 0;
                        response.Headers["X-Tmr-Capture-Id"] = Path.GetFileName(_captureDirectory);
                        return Results.File(new CaptureDownloadStream(source, length),
                            "application/octet-stream", enableRangeProcessing: true);
                    }
                    catch
                    {
                        source.Dispose();
                        throw;
                    }
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException)
                {
                    return Results.NotFound();
                }
            }
        }

        private static object? ReadRaw(string? directory)
        {
            if (directory is null)
            {
                return null;
            }
            try
            {
                var reader = RawCaptureReplayReader.Open(directory);
                return new { captureId = Path.GetFileName(directory), schema = reader.Schema.Values, frame = reader.ReadLatestCompleteFrame() };
            }
            catch (IOException)
            {
                return null;
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or InvalidOperationException or ArgumentOutOfRangeException)
            {
                return null;
            }
        }
    }

    // Raw writing can continue while ASP.NET sends the response. Seek and read against the
    // length captured with the request so range metadata and the bytes sent stay consistent.
    private sealed class CaptureDownloadStream(Stream source, long length) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => source.Position; set => source.Position = value; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            return source.Read(buffer, offset, Readable(count));
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => source.ReadAsync(buffer[..Readable(buffer.Length)], cancellationToken);

        public override long Seek(long offset, SeekOrigin origin)
            => origin == SeekOrigin.End
                ? source.Seek(checked(length + offset), SeekOrigin.Begin)
                : source.Seek(offset, origin);

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                source.Dispose();
            }
            base.Dispose(disposing);
        }

        private int Readable(int requested) => (int)Math.Clamp(length - Position, 0L, requested);
    }
}
