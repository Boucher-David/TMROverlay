using System.Text.Json;
using TmrOverlay.App.Cars;
using TmrOverlay.Core.History;

namespace TmrOverlay.App.History;

internal sealed class SessionHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly SessionHistoryOptions _options;
    internal SemaphoreSlim WriteLock { get; } = new(1, 1);

    public SessionHistoryStore(SessionHistoryOptions options)
    {
        _options = options;
    }

    public Task SaveAsync(HistoricalSessionSummary summary, CancellationToken cancellationToken)
    {
        return SaveAsync(summary, recover: false, cancellationToken);
    }

    public Task RecoverAsync(HistoricalSessionSummary summary, CancellationToken cancellationToken)
    {
        return SaveAsync(summary, recover: true, cancellationToken);
    }

    private async Task SaveAsync(HistoricalSessionSummary summary, bool recover, CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        await WriteLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sessionDirectory = GetSessionDirectory(summary);
            var summariesDirectory = Path.Combine(sessionDirectory, "summaries");
            Directory.CreateDirectory(summariesDirectory);
            var summaryPath = Path.Combine(summariesDirectory, $"{SessionHistoryPath.Slug(summary.SourceCaptureId)}.json");
            var aggregatePath = Path.Combine(sessionDirectory, "aggregate.json");
            var aggregate = await ReadAggregateAsync(aggregatePath, cancellationToken).ConfigureAwait(false);
            var summaryExists = File.Exists(summaryPath);
            var untrackedThroughUtc = aggregate?.UntrackedSessionsThroughUtc
                ?? aggregate?.UpdatedAtUtc ?? DateTimeOffset.MinValue;

            // Older backups may retain aggregate data without every individual
            // summary. An older, unlisted capture may already be in that total.
            // Retain its source file without guessing at a second contribution.
            var hasRecoveryReceipt = aggregate?.RecoveredCaptureIds?.Contains(
                summary.SourceCaptureId, StringComparer.OrdinalIgnoreCase) == true;
            var aggregateMayAlreadyIncludeCapture = aggregate is not null
                && (hasRecoveryReceipt
                    || (summaryExists
                        ? File.GetLastWriteTimeUtc(summaryPath) <= untrackedThroughUtc.UtcDateTime
                        : recover
                            && summary.FinishedAtUtc <= untrackedThroughUtc
                            && Directory.EnumerateFiles(summariesDirectory, "*.json").Count() < aggregate.SessionCount));
            if (!summaryExists)
            {
                await WriteAtomicallyAsync(summaryPath, summary, cancellationToken).ConfigureAwait(false);
            }

            if (aggregateMayAlreadyIncludeCapture)
            {
                if (recover && !summaryExists && !hasRecoveryReceipt)
                {
                    aggregate!.AggregateVersion = HistoricalDataVersions.AggregateVersion;
                    aggregate.UntrackedSessionsThroughUtc = untrackedThroughUtc;
                    (aggregate.RecoveredCaptureIds ??= []).Add(summary.SourceCaptureId);
                    await WriteAtomicallyAsync(aggregatePath, aggregate, cancellationToken).ConfigureAwait(false);
                }

                return;
            }

            if (recover && aggregate is null && File.Exists(aggregatePath))
            {
                // Keep an older-format aggregate intact. Retained source summaries
                // cannot reconstruct history whose capture files were pruned.
                return;
            }

            if (aggregate is null)
            {
                aggregate = await BuildFromStoredSummariesAsync(summariesDirectory, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                SessionHistoryAggregateBuilder.AddSummary(aggregate, summary, DateTimeOffset.UtcNow);
                (aggregate.RecoveredCaptureIds ??= []).Add(summary.SourceCaptureId);
            }

            aggregate.UntrackedSessionsThroughUtc = untrackedThroughUtc;
            await WriteAtomicallyAsync(aggregatePath, aggregate, cancellationToken).ConfigureAwait(false);
            await UpdateCarRadarCalibrationAsync(summary, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            WriteLock.Release();
        }
    }

    private static async Task<HistoricalSessionAggregate> BuildFromStoredSummariesAsync(
        string summariesDirectory,
        CancellationToken cancellationToken)
    {
        var summaries = new List<HistoricalSessionSummary>();
        foreach (var path in Directory.EnumerateFiles(summariesDirectory, "*.json"))
        {
            await using var stream = File.OpenRead(path);
            try
            {
                if (await JsonSerializer.DeserializeAsync<HistoricalSessionSummary>(stream, JsonOptions, cancellationToken)
                        .ConfigureAwait(false) is { } summary)
                {
                    summaries.Add(summary);
                }
            }
            catch (JsonException)
            {
                // A damaged source should not hide other readable summaries.
            }
        }

        return SessionHistoryAggregateBuilder.Rebuild(summaries, DateTimeOffset.UtcNow);
    }

    internal static async Task WriteAtomicallyAsync<T>(string path, T document, CancellationToken cancellationToken)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(document, JsonOptions), cancellationToken)
                .ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private string GetSessionDirectory(HistoricalSessionSummary summary)
    {
        return Path.Combine(
            _options.ResolvedHistoryRoot,
            "cars",
            summary.Combo.CarKey,
            "tracks",
            summary.Combo.TrackKey,
            "sessions",
            summary.Combo.SessionKey);
    }

    private string GetCarRadarCalibrationPath(HistoricalSessionSummary summary)
    {
        return Path.Combine(
            _options.ResolvedHistoryRoot,
            "cars",
            summary.Combo.CarKey,
            "radar-calibration.json");
    }

    private async Task UpdateCarRadarCalibrationAsync(
        HistoricalSessionSummary summary,
        CancellationToken cancellationToken)
    {
        if (CarSpecificationCatalog.Bundled.HasExactSpec(summary.Combo))
        {
            return;
        }

        var aggregatePath = GetCarRadarCalibrationPath(summary);
        var aggregate = await ReadCarRadarCalibrationAggregateAsync(aggregatePath, cancellationToken).ConfigureAwait(false)
            ?? new HistoricalCarRadarCalibrationAggregate();

        var changed = SessionHistoryAggregateBuilder.AddRadarCalibrationSummary(
            aggregate,
            summary,
            DateTimeOffset.UtcNow);
        if (!changed)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(aggregatePath)!);
        await File.WriteAllTextAsync(
                aggregatePath,
                JsonSerializer.Serialize(aggregate, JsonOptions),
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<HistoricalSessionAggregate?> ReadAggregateAsync(
        string aggregatePath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(aggregatePath))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(aggregatePath);
            var aggregate = await JsonSerializer.DeserializeAsync<HistoricalSessionAggregate>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false);
            return HistoricalDataVersions.SupportsAggregateVersion(aggregate?.AggregateVersion)
                ? aggregate
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<HistoricalCarRadarCalibrationAggregate?> ReadCarRadarCalibrationAggregateAsync(
        string aggregatePath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(aggregatePath))
        {
            return null;
        }

        await using var stream = File.OpenRead(aggregatePath);
        var aggregate = await JsonSerializer.DeserializeAsync<HistoricalCarRadarCalibrationAggregate>(
                stream,
                JsonOptions,
                cancellationToken)
            .ConfigureAwait(false);
        return aggregate?.AggregateVersion == HistoricalDataVersions.CarRadarCalibrationAggregateVersion
            ? aggregate
            : null;
    }
}
