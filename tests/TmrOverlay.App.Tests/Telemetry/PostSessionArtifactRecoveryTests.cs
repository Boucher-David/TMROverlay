using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using TmrOverlay.App.Analysis;
using TmrOverlay.App.Events;
using TmrOverlay.App.History;
using TmrOverlay.App.Storage;
using TmrOverlay.App.Telemetry;
using TmrOverlay.App.TrackMaps;
using TmrOverlay.Core.History;
using Xunit;

namespace TmrOverlay.App.Tests.Telemetry;

public sealed class PostSessionArtifactRecoveryTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task SavedCaptureSummaryRestoresTheAppHistoryAndAnalysisExactlyOnce(
        int legacySessionCount, bool retainedLegacySummary)
    {
        var root = Path.Combine(Path.GetTempPath(), $"tmr-post-session-recovery-{Guid.NewGuid():N}");
        try
        {
            var storage = CreateStorage(root);
            var historyOptions = new SessionHistoryOptions
            {
                Enabled = true,
                ResolvedUserHistoryRoot = storage.UserHistoryRoot,
                ResolvedBaselineHistoryRoot = storage.BaselineHistoryRoot
            };
            var analysisOptions = new PostRaceAnalysisOptions { Enabled = true };
            var captureId = "capture-20261213-194508-289";
            var directory = Path.Combine(storage.CaptureRoot, captureId);
            var accumulator = new HistoricalSessionAccumulator();
            accumulator.ApplySessionInfo("""
                WeekendInfo:
                 TrackID: 352
                 TrackName: limerock 2019 classic
                 TrackDisplayName: Lime Rock Park
                DriverInfo:
                 DriverCarIdx: 0
                 Drivers:
                 - CarIdx: 0
                   CarID: 187
                   CarPath: bmwm2g87
                SessionInfo:
                 CurrentSessionNum: 0
                 Sessions:
                 - SessionNum: 0
                   SessionType: Practice
                """);
            var started = DateTimeOffset.Parse("2026-12-13T19:45:08Z");
            var summary = accumulator.BuildSummary(captureId, started, started.AddMinutes(8), 0, 1);
            PostSessionEvidence.Save(directory, PostSessionEvidence.SessionSummary, summary, NullLogger.Instance);
            string? retainedSummaryPath = null;
            var retainedSummaryWriteTime = started.AddHours(1).UtcDateTime;
            if (legacySessionCount > 0)
            {
                var directoryInHistory = Path.Combine(storage.UserHistoryRoot, "cars", summary.Combo.CarKey,
                    "tracks", summary.Combo.TrackKey, "sessions", summary.Combo.SessionKey);
                Directory.CreateDirectory(directoryInHistory);
                var aggregate = new HistoricalSessionAggregate
                {
                    AggregateVersion = HistoricalDataVersions.AggregateVersionWithoutCaptureReceipts,
                    SessionCount = legacySessionCount,
                    BaselineSessionCount = 1,
                    UpdatedAtUtc = started.AddDays(1)
                };
                aggregate.FuelPerLapLiters.Add(1.5d);
                File.WriteAllText(Path.Combine(directoryInHistory, "aggregate.json"),
                    JsonSerializer.Serialize(aggregate, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                Assert.Equal(legacySessionCount, new SessionHistoryQueryService(historyOptions)
                    .Lookup(summary.Combo).UserAggregate?.SessionCount);
                if (retainedLegacySummary)
                {
                    var document = JsonSerializer.SerializeToNode(summary, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
                    document.Remove("collectionModelVersion");
                    var summaries = Path.Combine(directoryInHistory, "summaries");
                    Directory.CreateDirectory(summaries);
                    retainedSummaryPath = Path.Combine(summaries, $"{captureId}.json");
                    File.WriteAllText(retainedSummaryPath, document.ToJsonString());
                    File.SetLastWriteTimeUtc(retainedSummaryPath, retainedSummaryWriteTime);
                }
            }

            for (var restart = 0; restart < 2; restart++)
            {
                var history = new SessionHistoryStore(historyOptions);
                using var maintenance = new HistoryMaintenanceService(historyOptions, history,
                    new AppEventRecorder(storage), NullLogger<HistoryMaintenanceService>.Instance);
                await maintenance.RunAsync(CancellationToken.None);
                var analysis = new PostRaceAnalysisStore(historyOptions, analysisOptions);
                var pipeline = new PostRaceAnalysisPipeline(analysis, new AppEventRecorder(storage),
                    NullLogger<PostRaceAnalysisPipeline>.Instance);
                await PostSessionArtifactRecovery.RecoverSavedResultsAsync(storage.CaptureRoot,
                    history, pipeline, new TrackMapStore(storage),
                    recoverTrackMaps: true, NullLogger.Instance, CancellationToken.None);
                var restored = new SessionHistoryQueryService(historyOptions).Lookup(summary.Combo).UserAggregate;
                Assert.NotNull(restored);
                Assert.Equal(HistoricalDataVersions.AggregateVersion, restored.AggregateVersion);
                Assert.Equal(Math.Max(legacySessionCount, 1), restored.SessionCount);
                Assert.Equal(legacySessionCount > 0 ? 1 : 0, restored.FuelPerLapLiters.SampleCount);
                Assert.Equal(legacySessionCount > 0 ? 1.5d : null, restored.FuelPerLapLiters.Mean);
                if (retainedSummaryPath is not null)
                {
                    Assert.Equal(retainedSummaryWriteTime, File.GetLastWriteTimeUtc(retainedSummaryPath));
                }
                Assert.Single(analysis.LoadRecent(), item => item.SourceId == captureId);
            }

            Assert.True(File.Exists(Path.Combine(directory, PostSessionEvidence.DirectoryName, PostSessionEvidence.RaceAnalysis)));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ReopeningAfterAnotherCaptureRestoresAnInterruptedHistoryWriteExactlyOnce()
    {
        var root = Path.Combine(Path.GetTempPath(), $"tmr-history-recovery-{Guid.NewGuid():N}");
        try
        {
            var options = new SessionHistoryOptions
            {
                Enabled = true,
                ResolvedUserHistoryRoot = root,
                ResolvedBaselineHistoryRoot = Path.Combine(root, "baseline")
            };
            var store = new SessionHistoryStore(options);
            var startedAt = DateTimeOffset.Parse("2026-12-13T19:45:08Z");
            HistoricalSessionSummary Summary(string id) =>
                new HistoricalSessionAccumulator().BuildSummary(id, startedAt, startedAt.AddMinutes(8), 0, 1);

            var interrupted = Summary("capture-interrupted");
            var historyDirectory = Path.Combine(root, "cars", interrupted.Combo.CarKey,
                "tracks", interrupted.Combo.TrackKey, "sessions", interrupted.Combo.SessionKey);
            await store.SaveAsync(Summary("capture-baseline"), CancellationToken.None);
            var interruptedPath = Path.Combine(historyDirectory, "summaries", "capture-interrupted.json");
            await SessionHistoryStore.WriteAtomicallyAsync(interruptedPath, interrupted, CancellationToken.None);
            File.SetLastWriteTimeUtc(interruptedPath, DateTime.UtcNow.AddMinutes(-1));
            await store.SaveAsync(Summary("capture-later"), CancellationToken.None);

            await new SessionHistoryStore(options).RecoverAsync(interrupted, CancellationToken.None);
            await new SessionHistoryStore(options).RecoverAsync(interrupted, CancellationToken.None);

            var aggregate = new SessionHistoryQueryService(options).Lookup(interrupted.Combo).UserAggregate;
            Assert.NotNull(aggregate);
            Assert.Equal(3, aggregate.SessionCount);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static AppStorageOptions CreateStorage(string root)
    {
        return new AppStorageOptions
        {
            AppDataRoot = root,
            CaptureRoot = Path.Combine(root, "captures"),
            UserHistoryRoot = Path.Combine(root, "history", "user"),
            BaselineHistoryRoot = Path.Combine(root, "history", "baseline"),
            LogsRoot = Path.Combine(root, "logs"),
            SettingsRoot = Path.Combine(root, "settings"),
            DiagnosticsRoot = Path.Combine(root, "diagnostics"),
            TrackMapRoot = Path.Combine(root, "track-maps"),
            EventsRoot = Path.Combine(root, "events"),
            RuntimeStatePath = Path.Combine(root, "runtime-state.json")
        };
    }
}
