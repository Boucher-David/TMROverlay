using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TmrOverlay.App.Diagnostics;
using TmrOverlay.App.Diagnostics.Lan;
using TmrOverlay.App.History;
using TmrOverlay.App.Overlays.BrowserSources;
using TmrOverlay.App.Performance;
using TmrOverlay.App.Settings;
using TmrOverlay.App.Storage;
using TmrOverlay.App.Telemetry;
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
        live = live with { LatestSample = live.LatestSample! with { FuelUsePerHourKg = double.NaN } };
        using var failures = new OverlayFailureLogProvider();
        var history = new SessionHistoryQueryService(new SessionHistoryOptions
        {
            ResolvedUserHistoryRoot = storage.UserHistoryRoot,
            ResolvedBaselineHistoryRoot = storage.BaselineHistoryRoot
        });
        var service = new LanTelemetryShare(
            new FixedTelemetry(live),
            capture,
            new BrowserOverlayModelFactory(history),
            new AppSettingsStore(storage),
            new AppPerformanceState(),
            new LiveOverlayWindowCaptureStore(storage),
            failures,
            NullLogger<LanTelemetryShare>.Instance,
            findListenAddress: () => IPAddress.Loopback);

        try
        {
            const string captureId = "capture-20261213-120000-000";
            var capturePath = Path.Combine(storage.CaptureRoot, captureId);
            Directory.CreateDirectory(capturePath);
            WriteInProgressCapture(Path.Combine(capturePath, "telemetry.bin"));
            capture.MarkCaptureStarted(capturePath, now);
            Assert.Null(await service.SetEnabledAsync(true));
            var url = new Uri(Assert.IsType<string>(service.Url));
            using var client = new HttpClient { BaseAddress = new Uri(url.GetLeftPart(UriPartial.Authority)) };

            using var unauthorized = await client.GetAsync("/api/live");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
            using var unauthorizedCrop = await client.GetAsync("/api/windows/flags");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedCrop.StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", url.Fragment[1..]);
            using var json = JsonDocument.Parse(await client.GetStringAsync("/api/live"));
            Assert.Equal("NaN", json.RootElement.GetProperty("live")
                .GetProperty("latestSample").GetProperty("fuelUsePerHourKg").GetString());
            Assert.NotEmpty(json.RootElement.GetProperty("overlayModels").EnumerateObject());

            using var complete = await client.GetAsync("/api/raw/telemetry.bin");
            Assert.Equal(68, (await complete.Content.ReadAsByteArrayAsync()).Length);
            Assert.Equal(captureId, Assert.Single(complete.Headers.GetValues("X-Tmr-Capture-Id")));
            using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/raw/telemetry.bin");
            rangeRequest.Headers.Range = new RangeHeaderValue(64, null);
            using var range = await client.SendAsync(rangeRequest);
            Assert.Equal(HttpStatusCode.PartialContent, range.StatusCode);
            Assert.Equal(4, (await range.Content.ReadAsByteArrayAsync()).Length);
            Assert.Equal(68, range.Content.Headers.ContentRange?.Length);
            Assert.Null(await service.SetEnabledAsync(false));
            Assert.Null(service.Url);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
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

    private sealed record FixedTelemetry(LiveTelemetrySnapshot Value) : ILiveTelemetrySource
    {
        public LiveTelemetrySnapshot Snapshot() => Value;
    }
}
