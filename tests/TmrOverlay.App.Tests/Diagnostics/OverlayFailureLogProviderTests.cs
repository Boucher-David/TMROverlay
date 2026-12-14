using System.Text.Json;
using Microsoft.Extensions.Logging;
using TmrOverlay.App.Diagnostics.Lan;
using Xunit;

namespace TmrOverlay.App.Tests.Diagnostics;

public sealed class OverlayFailureLogProviderTests
{
    [Fact]
    public void Snapshot_UsesTheStructuredOverlayIdAndOmitsExceptionText()
    {
        using var provider = new OverlayFailureLogProvider();
        var logger = provider.CreateLogger("TmrOverlay.App.Overlays.SimpleTelemetry.SimpleTelemetryOverlayForm");
        logger.LogWarning(new InvalidOperationException("private provider detail"),
            "Overlay {OverlayId} {Stage} failed.", "session-weather", "refresh");

        var entry = Assert.Single(provider.Snapshot());
        Assert.Equal("session-weather", entry.OverlayId);
        Assert.Equal("refresh", entry.Stage);
        Assert.Equal(nameof(InvalidOperationException), entry.ExceptionType);
        Assert.DoesNotContain("private provider detail", JsonSerializer.Serialize(entry), StringComparison.Ordinal);
    }

    [Fact]
    public void Snapshot_KeepsRecentOverlayFailuresAndIgnoresUnrelatedLogs()
    {
        using var provider = new OverlayFailureLogProvider();
        var logger = provider.CreateLogger("TmrOverlay.App.Overlays.Flags.FlagsOverlayForm");
        logger.LogWarning("Ordinary warning without an exception.");
        Assert.Empty(provider.Snapshot());

        for (var index = 0; index < 65; index++)
        {
            logger.LogError("Overlay {Stage} failed.", $"paint-{index}");
        }
        provider.CreateLogger("TmrOverlay.App.Telemetry.TelemetryCaptureHostedService")
            .LogError("Unrelated telemetry failure.");

        var entries = provider.Snapshot();
        Assert.Equal(64, entries.Length);
        Assert.All(entries, entry => Assert.Equal("flags", entry.OverlayId));
        Assert.Equal("paint-1", entries[0].Stage);
        Assert.Equal("paint-64", entries[^1].Stage);
    }
}
