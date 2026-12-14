using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TmrOverlay.App.History;
using TmrOverlay.App.Overlays.DesignV2;
using TmrOverlay.App.Overlays.GapToLeader;
using TmrOverlay.App.Overlays.Relative;
using TmrOverlay.App.Overlays.Standings;
using TmrOverlay.App.Overlays.StreamChat;
using TmrOverlay.App.Performance;
using TmrOverlay.App.Storage;
using TmrOverlay.App.Telemetry;
using TmrOverlay.App.TrackMaps;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class DesignV2TableVisibilityTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public Task Standings_ChromeOnlyClipsTheWindowRegionAndRestoresItWhenRowsArrive(bool header, bool footer) => RunOnUiThread(() =>
    {
        var definition = StandingsOverlayDefinition.Definition;
        var source = new PreviewSource { ClockOnly = true };
        using var fixture = new TableFixture();
        using var form = fixture.Create(DesignV2LiveOverlayKind.Standings, definition, source, header, footer);
        var fullWidth = form.ClientSize.Width;
        var fullHeight = form.ClientSize.Height;
        var tablePoint = new Point(form.ClientSize.Width / 2, fullHeight / 2);
        form.RefreshForDiagnostics();

        Assert.True(form.DiagnosticShouldRender);
        Assert.Equal(fullWidth, form.ClientSize.Width);
        Assert.Equal(fullHeight, form.ClientSize.Height);
        var expectedWidth = footer ? 358 : 256;
        Assert.Equal(expectedWidth, form.DiagnosticSurfaceWidth);
        Assert.Equal(expectedWidth, form.DiagnosticAppliedRegionWidth);
        Assert.False(form.Region!.IsVisible(fullWidth - 20, 16));
        Assert.Equal(StandingsOverlaySizing.ChromeOnlyHeight(header, footer), form.DiagnosticSurfaceHeight);
        Assert.Equal(header, form.DiagnosticLayout.ShowHeader);
        Assert.Equal(footer, form.DiagnosticLayout.ShowFooter);
        Assert.False(form.Region!.IsVisible(tablePoint));

        source.ClockOnly = false;
        form.RefreshForDiagnostics();

        Assert.True(form.DiagnosticShouldRender);
        Assert.NotEmpty(form.DiagnosticLayout.BodyLayout!.Rows!);
        Assert.Equal(fullWidth, form.DiagnosticSurfaceWidth);
        Assert.True(form.Region!.IsVisible(fullWidth - 20, 16));
        Assert.Equal(form.ClientSize.Height, form.DiagnosticSurfaceHeight);
        Assert.True(form.Region!.IsVisible(tablePoint));
    });

    [Fact]
    public Task GapToLeader_DoesNotExposeEmptyWindowBeforeTheGraphIsReady() => RunOnUiThread(() =>
    {
        var source = new PreviewSource { Session = OverlaySessionKind.Practice };
        using var fixture = new TableFixture();
        using var form = fixture.Create(DesignV2LiveOverlayKind.GapToLeader, GapToLeaderOverlayDefinition.Definition, source);

        Assert.True(form.OwnsTelemetryVisibility);
        Assert.Equal(0d, form.Opacity);
        form.RefreshForDiagnostics();
        Assert.False(form.DiagnosticShouldRender);
        Assert.Equal(0d, form.Opacity);
    });

    [Fact]
    public Task Relative_RegainsActualOpacityThroughTheNativeFadeTimer() => RunOnUiThread(() =>
    {
        var source = new PreviewSource();
        using var fixture = new TableFixture();
        using var form = fixture.Create(DesignV2LiveOverlayKind.Relative, RelativeOverlayDefinition.Definition, source);
        Assert.True(form.OwnsTelemetryVisibility);
        Assert.Equal(0d, form.Opacity);

        form.RefreshForDiagnostics();
        Assert.True(form.DiagnosticShouldRender);
        PumpUntil(() => form.Opacity > 0.99d);

        source.Session = OverlaySessionKind.Qualifying;
        form.RefreshForDiagnostics();
        Assert.False(form.DiagnosticShouldRender);
        PumpUntil(() => form.Opacity <= 0.001d);

        source.Session = OverlaySessionKind.Practice;
        form.RefreshForDiagnostics();
        Assert.True(form.DiagnosticShouldRender);
        PumpUntil(() => form.Opacity > 0.99d);
    });

    private static Task RunOnUiThread(Action run)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                run();
                completion.TrySetResult();
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static void PumpUntil(Func<bool> complete)
    {
        var timer = Stopwatch.StartNew();
        while (!complete() && timer.Elapsed < TimeSpan.FromSeconds(2))
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }

        Assert.True(complete(), "Native opacity did not reach its expected value.");
    }

    private sealed class PreviewSource : ILiveTelemetrySource
    {
        public bool ClockOnly { get; set; }

        public OverlaySessionKind Session { get; set; } = OverlaySessionKind.Practice;

        public LiveTelemetrySnapshot Snapshot()
        {
            var snapshot = SessionPreviewTelemetryFixtures.Build(Session, DateTimeOffset.UtcNow, 1);
            return ClockOnly ? snapshot with
            {
                Models = snapshot.Models with
                {
                    Scoring = LiveScoringModel.Empty,
                    Timing = LiveTimingModel.Empty with
                    {
                        FocusRow = snapshot.Models.Timing.FocusRow! with { LastLapTimeSeconds = 93.112d }
                    }
                }
            } : snapshot;
        }
    }

    private sealed class TableFixture : IDisposable
    {
        private readonly AppPerformanceState _performance = new();
        private readonly AppStorageOptions _storage = AppStorageOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:AppDataRoot"] = Path.Combine(Path.GetTempPath(), "tmr-table-test-" + Guid.NewGuid().ToString("N"))
            }).Build());
        private readonly StreamChatOverlaySource _chat;

        public TableFixture() => _chat = new StreamChatOverlaySource(NullLogger<StreamChatOverlaySource>.Instance, _performance);

        public DesignV2LiveOverlayForm Create(DesignV2LiveOverlayKind kind, OverlayDefinition definition, PreviewSource source,
            bool header = true, bool footer = false)
        {
            var settings = new OverlaySettings { Id = definition.Id, Width = definition.DefaultWidth, Height = 480, Opacity = 1d };
            settings.SetBooleanOption(OverlayOptionKeys.ChromeHeaderTimeRemainingPractice, header);
            settings.SetBooleanOption(OverlayOptionKeys.ChromeFooterFocusLapTimesPractice, footer);
            return new(kind, definition, source, new TrackMapStore(_storage),
                new SessionHistoryQueryService(new SessionHistoryOptions
                {
                    Enabled = false,
                    ResolvedUserHistoryRoot = _storage.UserHistoryRoot,
                    ResolvedBaselineHistoryRoot = _storage.BaselineHistoryRoot
                }),
                _chat, _performance, NullLogger.Instance, settings,
                "Segoe UI", "Metric", () => { });
        }

        public void Dispose() => _chat.Dispose();
    }
}
