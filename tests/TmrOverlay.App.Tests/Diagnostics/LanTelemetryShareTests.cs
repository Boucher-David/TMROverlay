using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TmrOverlay.App.Diagnostics;
using TmrOverlay.App.Diagnostics.Lan;
using TmrOverlay.App.Events;
using TmrOverlay.App.History;
using TmrOverlay.App.Localhost;
using TmrOverlay.App.Overlays.BrowserSources;
using TmrOverlay.App.Performance;
using TmrOverlay.App.Settings;
using TmrOverlay.App.Storage;
using TmrOverlay.App.Telemetry;
using TmrOverlay.App.TrackMaps;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.Diagnostics;

public sealed class LanTelemetryShareTests
{
    [Fact]
    public async Task Loopback_RequiresTheSettingsTokenAndPreservesPartialCaptureAndNonFiniteSdkValues()
    {
        var root = Path.Combine(Path.GetTempPath(), "tmr-overlay-lan-test", Guid.NewGuid().ToString("N"));
        var storage = new AppStorageOptions
        {
            AppDataRoot = root,
            CaptureRoot = Path.Combine(root, "captures"),
            UserHistoryRoot = Path.Combine(root, "history", "user"),
            BaselineHistoryRoot = Path.Combine(root, "history", "baseline"),
            LogsRoot = Path.Combine(root, "logs"),
            SettingsRoot = Path.Combine(root, "settings"),
            DiagnosticsRoot = Path.Combine(root, "diagnostics"),
            TrackMapRoot = Path.Combine(root, "track-maps", "user"),
            EventsRoot = Path.Combine(root, "logs", "events"),
            RuntimeStatePath = Path.Combine(root, "runtime-state.json")
        };
        var capture = new TelemetryCaptureState();
        var now = DateTimeOffset.UtcNow;
        var live = SessionPreviewTelemetryFixtures.Build(OverlaySessionKind.Race, now, 1);
        var strategy = TireCrossoverDecision.Evaluate("wetting", 0, 8, 0, 2.4) with
        {
            Audit = new TireCrossoverAudit(42, "fixture-car", 4, 0.11, false, null, null,
                [new TireComparatorLap(42, false, 95d, 240d, false)])
        };
        live = live with
        {
            LatestSample = live.LatestSample! with { FuelUsePerHourKg = double.NaN },
            TireCrossover = strategy,
            HasSessionInfoForCurrentCollection = true
        };
        using var failures = new OverlayFailureLogProvider();
        var history = new SessionHistoryQueryService(new SessionHistoryOptions
        {
            ResolvedUserHistoryRoot = storage.UserHistoryRoot,
            ResolvedBaselineHistoryRoot = storage.BaselineHistoryRoot
        });
        using var portReservation = new TcpListener(IPAddress.Loopback, 0);
        portReservation.Start();
        var localhostOptions = new LocalhostOverlayOptions
        {
            Enabled = true, Host = IPAddress.Loopback.ToString(), Port = ((IPEndPoint)portReservation.LocalEndpoint).Port
        };
        portReservation.Stop();
        var localhostState = new LocalhostOverlayState(localhostOptions);
        var telemetry = new FreshTelemetry(live);
        var modelFactory = new BrowserOverlayModelFactory(history);
        var settings = new AppSettingsStore(storage);
        var performance = new AppPerformanceState();
        var service = new LanTelemetryShare(
            telemetry,
            capture,
            modelFactory,
            settings,
            performance,
            new LiveOverlayWindowCaptureStore(storage),
            failures,
            NullLogger<LanTelemetryShare>.Instance,
            findListenAddress: () => IPAddress.Loopback,
            postSession: new LanPostSessionArtifacts(storage, new IbtAnalysisOptions { TelemetryRoot = root },
                new LiveModelParityOptions(), new LiveOverlayDiagnosticsOptions(), new FuelV2CaptureOptions()),
            localhost: localhostState);
        var localhost = new LocalhostOverlayHostedService(localhostOptions, telemetry,
            new TrackMapStore(storage, Path.Combine(root, "bundled-maps")), settings, modelFactory, localhostState,
            new AppEventRecorder(storage), performance, NullLogger<LocalhostOverlayHostedService>.Instance, service, capture);

        try
        {
            const string captureId = "capture-20261213-120000-000";
            var capturePath = Path.Combine(storage.CaptureRoot, captureId);
            Directory.CreateDirectory(capturePath);
            WriteInProgressCapture(Path.Combine(capturePath, "telemetry.bin"));
            capture.MarkCaptureStarted(capturePath, now);
            Assert.Null(await service.SetEnabledAsync(true));
            await localhost.StartAsync(CancellationToken.None);
            var url = new Uri(Assert.IsType<string>(service.Url));
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false })
            {
                BaseAddress = new Uri(url.GetLeftPart(UriPartial.Authority)),
                Timeout = TimeSpan.FromSeconds(10)
            };

            using var unauthorized = await client.GetAsync("/api/live");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
            using var unauthorizedCrop = await client.GetAsync("/api/windows/flags");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedCrop.StatusCode);
            using var unauthorizedResults = await client.GetAsync("/api/results");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedResults.StatusCode);
            using var unauthorizedInput = await client.GetAsync("/api/settings-input");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedInput.StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", url.Fragment[1..]);
            var input = Assert.IsType<SettingsInputTrace>(service.ActiveSettingsInputTrace);
            input.Heartbeat();
            input.Record("sidebar-click", "general", "car-radar");
            using (var inputJson = JsonDocument.Parse(await client.GetStringAsync("/api/settings-input")))
            {
                Assert.Equal(1, inputJson.RootElement.GetProperty("heartbeatCount").GetInt64());
                var click = Assert.Single(inputJson.RootElement.GetProperty("events").EnumerateArray());
                Assert.Equal("car-radar", click.GetProperty("target").GetString());
            }
            using var workspace = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false })
            {
                BaseAddress = new Uri(localhostOptions.Prefix), Timeout = TimeSpan.FromSeconds(10)
            };
            workspace.DefaultRequestHeaders.Add("X-TMR-Workspace", "pit-wall");
            workspace.DefaultRequestHeaders.Add("X-TMR-Client", "test-browser");
            using var batch = JsonDocument.Parse(await workspace.GetStringAsync(
                "/api/overlay-model/pit-wall?pitWallPanels=track-rings,track-rows,session-weather"));
            Assert.True(batch.RootElement.GetProperty("captureDiagnostics").GetBoolean());
            var generatedAt = batch.RootElement.GetProperty("generatedAtUtc").GetDateTimeOffset();
            var sequence = batch.RootElement.GetProperty("telemetrySequence").GetInt64();
            var render = new PitWallRenderTiming(2, 11.5, 6.5);
            var report = new PitWallBrowserReport(generatedAt, sequence, 1280, 900, 1.5, null, "class", 3,
                render, render, null, 0, null,
                [new PitWallPanelReport("track-rings", generatedAt, false, 300, 260, 200, 200, render, 1, "TypeError")]);
            var reportJson = JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            using var crossOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/pit-wall/diagnostics")
            {
                Content = new StringContent(reportJson, Encoding.UTF8, "application/json")
            };
            crossOrigin.Headers.Add("Origin", "http://example.invalid");
            using var rejected = await workspace.SendAsync(crossOrigin);
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
            using var reportContent = new StringContent(reportJson, Encoding.UTF8, "application/json");
            using var posted = await workspace.PostAsync("/api/pit-wall/diagnostics", reportContent);
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);

            using var json = JsonDocument.Parse(await client.GetStringAsync("/api/live"));
            Assert.Equal("NaN", json.RootElement.GetProperty("live")
                .GetProperty("latestSample").GetProperty("fuelUsePerHourKg").GetString());
            Assert.NotEmpty(json.RootElement.GetProperty("overlayModels").EnumerateObject());
            var workspaceCapture = Assert.Single(json.RootElement.GetProperty("pitWallWorkspaces").EnumerateArray());
            var served = workspaceCapture.GetProperty("served");
            Assert.Equal(sequence, served.GetProperty("telemetrySequence").GetInt64());
            Assert.Equal(live.LatestSample!.SessionTick, served.GetProperty("sessionTick").GetInt32());
            var servedPanels = served.GetProperty("panels");
            Assert.Equal(batch.RootElement.GetProperty("panels").GetRawText(), servedPanels.GetRawText());
            var capturedReport = workspaceCapture.GetProperty("report");
            Assert.Equal(generatedAt, capturedReport.GetProperty("generatedAtUtc").GetDateTimeOffset());
            var panelReport = Assert.Single(capturedReport.GetProperty("panels").EnumerateArray());
            Assert.Equal("TypeError", panelReport.GetProperty("lastError").GetString());
            Assert.Equal(6.5, panelReport.GetProperty("render").GetProperty("maximumMilliseconds").GetDouble());
            var capturedStrategy = json.RootElement.GetProperty("live").GetProperty("tireCrossover");
            var pitWall = json.RootElement.GetProperty("overlayModels").GetProperty("pit-wall")
                .GetProperty("model").GetProperty("pitWall");
            Assert.True(pitWall.TryGetProperty("tireCrossover", out var displayedStrategy), pitWall.GetRawText());
            Assert.Equal("Wet option worth assessing", capturedStrategy.GetProperty("status").GetString());
            Assert.Equal(capturedStrategy.GetRawText(), displayedStrategy.GetRawText());
            Assert.Single(capturedStrategy.GetProperty("audit").GetProperty("laps").EnumerateArray());

            using var complete = await client.GetAsync("/api/raw/telemetry.bin");
            Assert.Equal(68, (await complete.Content.ReadAsByteArrayAsync()).Length);
            Assert.Equal(captureId, Assert.Single(complete.Headers.GetValues("X-Tmr-Capture-Id")));
            using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/raw/telemetry.bin");
            rangeRequest.Headers.Range = new RangeHeaderValue(64, null);
            using var range = await client.SendAsync(rangeRequest);
            Assert.Equal(HttpStatusCode.PartialContent, range.StatusCode);
            Assert.Equal(4, (await range.Content.ReadAsByteArrayAsync()).Length);
            Assert.Equal(68, range.Content.Headers.ContentRange?.Length);

            capture.MarkCaptureStopped();
            capture.MarkCaptureStarted(Path.Combine(storage.CaptureRoot, "capture-20261213-130000-000"), now.AddHours(1));
            using (var emptyIndex = JsonDocument.Parse(await client.GetStringAsync("/api/results")))
            {
                Assert.Empty(emptyIndex.RootElement.GetProperty("captures").EnumerateArray());
            }
            PostSessionEvidence.Save(capturePath, PostSessionEvidence.TrackMap, new { State = "generated" },
                NullLogger.Instance);
            PostSessionEvidence.Save(capturePath, PostSessionEvidence.Geometry, new { TrackId = 352 },
                NullLogger.Instance);
            PostSessionEvidence.Save(capturePath, PostSessionEvidence.TireCrossover,
                new TireCrossoverSessionEvidence([], [new TireCrossoverEvent(240d, strategy, 14501, 17)]),
                NullLogger.Instance);
            File.WriteAllText(Path.Combine(capturePath, "ignore-me.json"), "{}");
            using var index = JsonDocument.Parse(await client.GetStringAsync("/api/results"));
            var completed = Assert.Single(index.RootElement.GetProperty("captures").EnumerateArray());
            Assert.Equal(captureId, completed.GetProperty("captureId").GetString());
            Assert.Equal(3, completed.GetProperty("artifacts").GetArrayLength());
            using var downloaded = await client.GetAsync($"/api/results/{captureId}/track-map-geometry");
            Assert.Equal(HttpStatusCode.OK, downloaded.StatusCode);
            Assert.Equal(captureId, Assert.Single(downloaded.Headers.GetValues("X-Tmr-Capture-Id")));
            using var result = JsonDocument.Parse(await downloaded.Content.ReadAsStringAsync());
            Assert.Equal(352, result.RootElement.GetProperty("trackId").GetInt32());
            using var tireEvidence = JsonDocument.Parse(await client.GetStringAsync($"/api/results/{captureId}/tire-crossover"));
            var savedDecision = Assert.Single(tireEvidence.RootElement.GetProperty("decisions").EnumerateArray());
            Assert.Equal(14501, savedDecision.GetProperty("sdkTick").GetInt32());
            Assert.Equal(17, savedDecision.GetProperty("sessionInfoUpdate").GetInt32());
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/results/{captureId}/ignore-me.json")).StatusCode);
            Assert.Null(await service.SetEnabledAsync(false));
            Assert.Null(service.Url);
            Assert.Null(service.ActiveSettingsInputTrace);
        }
        finally
        {
            await localhost.StopAsync(CancellationToken.None);
            await service.StopAsync(CancellationToken.None);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void SettingsInputTrace_KeepsOnlyRecentEventsAndClearsOnNewLink()
    {
        var trace = new SettingsInputTrace();
        for (var i = 0; i <= SettingsInputTrace.Capacity; i++)
        {
            trace.Record("mouse-down", "car-radar");
        }

        trace.Heartbeat();
        var snapshot = trace.Snapshot();
        Assert.Equal(SettingsInputTrace.Capacity, snapshot.Events.Count);
        Assert.Equal(2, snapshot.Events[0].Sequence);
        Assert.NotNull(snapshot.LastHeartbeatAtUtc);

        trace.Reset();
        var reset = trace.Snapshot();
        Assert.Empty(reset.Events);
        Assert.Null(reset.LastHeartbeatAtUtc);
        Assert.Equal(0, reset.HeartbeatCount);
    }

    private static void WriteInProgressCapture(string path)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("TMRCAP01"u8);
        writer.Write(1);
        writer.Write(60);
        writer.Write(4);
        writer.Write(1);
        writer.Write(0L);
        writer.Write(new byte[36 + 16]);
    }

    private sealed record FreshTelemetry(LiveTelemetrySnapshot Value) : ILiveTelemetrySource
    {
        public LiveTelemetrySnapshot Snapshot() => Value with { LastUpdatedAtUtc = DateTimeOffset.UtcNow };
    }
}
