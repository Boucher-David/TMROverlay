using Microsoft.Extensions.Logging;
using TmrOverlay.App.Analysis;
using TmrOverlay.App.History;
using TmrOverlay.App.TrackMaps;
using TmrOverlay.Core.History;

namespace TmrOverlay.App.Telemetry;

internal static class PostSessionArtifactRecovery
{
    public static async Task RecoverSavedResultsAsync(
        string captureRoot,
        SessionHistoryStore history,
        PostRaceAnalysisPipeline analysis,
        TrackMapStore trackMaps,
        bool recoverTrackMaps,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(captureRoot))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(captureRoot, "capture-*").Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var captureId = Path.GetFileName(directory);
                var summary = PostSessionEvidence.Read<HistoricalSessionSummary>(directory, PostSessionEvidence.SessionSummary, logger);
                if (summary is not null && MatchesCapture(summary, captureId))
                {
                    await history.RecoverAsync(summary, cancellationToken).ConfigureAwait(false);
                    var hasCaptureAnalysis = File.Exists(Path.Combine(directory, PostSessionEvidence.DirectoryName, PostSessionEvidence.RaceAnalysis));
                    if ((!hasCaptureAnalysis || !analysis.Contains(summary))
                        && await analysis.SaveFromSummaryAsync(summary, cancellationToken).ConfigureAwait(false) is { } saved
                        && !hasCaptureAnalysis)
                    {
                        PostSessionEvidence.Save(directory, PostSessionEvidence.RaceAnalysis, saved, logger);
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Could not restore the saved session summary from {CaptureDirectory}.", directory);
            }

            try
            {
                var geometryPath = Path.Combine(directory, PostSessionEvidence.DirectoryName, PostSessionEvidence.Geometry);
                if (recoverTrackMaps && File.Exists(geometryPath)
                    && TryReadCaptureTrack(directory) is { } track)
                {
                    trackMaps.RecoverCapturedGeometry(geometryPath, Path.GetFileName(directory), track);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Could not restore saved track geometry from {CaptureDirectory}.", directory);
            }
        }
    }

    public static IEnumerable<string> FindInterruptedCaptures(string captureRoot, ILogger logger)
    {
        if (!Directory.Exists(captureRoot))
        {
            yield break;
        }

        foreach (var directory in Directory.EnumerateDirectories(captureRoot, "capture-*"))
        {
            var status = PostSessionEvidence.Read<ArtifactStatus>(directory, PostSessionEvidence.ArtifactStatus, logger);
            if (status?.CaptureId == Path.GetFileName(directory) && status.State is "processing" or "deferred")
            {
                yield return directory;
            }
        }
    }

    private sealed record ArtifactStatus(string? CaptureId, string? State);

    private static bool MatchesCapture(HistoricalSessionSummary summary, string captureId)
    {
        var expected = HistoricalComboIdentity.From(new HistoricalSessionContext
        {
            Car = summary.Car,
            Track = summary.Track,
            Session = summary.Session,
            Conditions = new HistoricalSessionInfoConditions()
        });
        return summary.SourceCaptureId == captureId
            && summary.SummaryVersion == HistoricalDataVersions.SummaryVersion
            && summary.Combo.CarKey == expected.CarKey
            && summary.Combo.TrackKey == expected.TrackKey
            && summary.Combo.SessionKey == expected.SessionKey;
    }

    public static HistoricalTrackIdentity? TryReadCaptureTrack(string captureDirectory)
    {
        var path = Path.Combine(captureDirectory, "latest-session.yaml");
        if (!File.Exists(path))
        {
            return null;
        }

        var track = SessionInfoSummaryParser.Parse(File.ReadAllText(path)).Track;
        return track.TrackId is not null || track.TrackName is not null ? track : null;
    }
}
