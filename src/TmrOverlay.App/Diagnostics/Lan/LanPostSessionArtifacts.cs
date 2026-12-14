using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using TmrOverlay.App.Storage;
using TmrOverlay.App.Telemetry;

namespace TmrOverlay.App.Diagnostics.Lan;

internal sealed class LanPostSessionArtifacts(
    AppStorageOptions storage,
    IbtAnalysisOptions ibt,
    LiveModelParityOptions parity,
    LiveOverlayDiagnosticsOptions overlays,
    FuelV2CaptureOptions fuel)
{
    private static readonly Regex CaptureName = new(@"\Acapture-[0-9]{8}-[0-9]{6}-[0-9]{3}\z",
        RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public IResult List()
    {
        var captures = new List<object>();
        if (Directory.Exists(storage.CaptureRoot))
        {
            foreach (var directory in Directory.EnumerateDirectories(storage.CaptureRoot, "capture-*")
                         .OrderByDescending(path => path, StringComparer.Ordinal))
            {
                var captureId = Path.GetFileName(directory);
                if (!CaptureName.IsMatch(captureId))
                {
                    continue;
                }

                var artifacts = FindArtifacts(captureId).ToArray();
                if (artifacts.Length > 0)
                {
                    captures.Add(new { captureId, artifacts });
                }
            }
        }

        return Results.Json(new { schemaVersion = 1, captures }, JsonOptions);
    }

    public IResult Download(string relative, HttpResponse response)
    {
        var parts = relative.Split('/', 2);
        if (parts.Length != 2 || !CaptureName.IsMatch(parts[0]))
        {
            return Results.NotFound();
        }

        var artifact = FindArtifacts(parts[0]).FirstOrDefault(item => item.Id == parts[1]);
        if (artifact is null)
        {
            return Results.NotFound();
        }

        try
        {
            var source = new FileStream(artifact.FullPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            response.Headers["X-Tmr-Capture-Id"] = parts[0];
            return Results.File(source, "application/json", enableRangeProcessing: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Results.NotFound();
        }
    }

    private IEnumerable<Artifact> FindArtifacts(string captureId)
    {
        var directory = Path.Combine(storage.CaptureRoot, captureId);
        if (!IsLocalDirectory(directory))
        {
            yield break;
        }

        var known = new (string Id, string RelativePath)[]
        {
            ("artifact-status", Path.Combine(PostSessionEvidence.DirectoryName, PostSessionEvidence.ArtifactStatus)),
            ("session-summary", Path.Combine(PostSessionEvidence.DirectoryName, PostSessionEvidence.SessionSummary)),
            ("post-race-analysis", Path.Combine(PostSessionEvidence.DirectoryName, PostSessionEvidence.RaceAnalysis)),
            ("track-map-result", Path.Combine(PostSessionEvidence.DirectoryName, PostSessionEvidence.TrackMap)),
            ("track-map-geometry", Path.Combine(PostSessionEvidence.DirectoryName, PostSessionEvidence.Geometry)),
            ("tire-crossover", Path.Combine(PostSessionEvidence.DirectoryName, PostSessionEvidence.TireCrossover)),
            ("telemetry-synthesis", "capture-synthesis.json"),
            ("model-parity", parity.OutputFileName),
            ("overlay-diagnostics", overlays.OutputFileName),
            ("ibt-status", Path.Combine(ibt.OutputDirectoryName, "status.json")),
            ("ibt-schema", Path.Combine(ibt.OutputDirectoryName, "ibt-schema-summary.json")),
            ("ibt-schema-comparison", Path.Combine(ibt.OutputDirectoryName, "ibt-vs-live-schema.json")),
            ("ibt-field-summary", Path.Combine(ibt.OutputDirectoryName, "ibt-field-summary.json")),
            ("ibt-local-car", Path.Combine(ibt.OutputDirectoryName, "ibt-local-car-summary.json"))
        };
        foreach (var (id, path) in known)
        {
            if (FindFile(directory, id, path) is { } artifact)
            {
                yield return artifact;
            }
        }

        if (ResolveChild(directory, fuel.CaptureDirectoryName) is { } fuelDirectory && IsLocalDirectory(fuelDirectory))
        {
            foreach (var path in Directory.EnumerateFiles(fuelDirectory, "*.json").Order(StringComparer.Ordinal))
            {
                var name = Path.GetFileName(path);
                if (name.EndsWith("-" + fuel.OutputFileName, StringComparison.Ordinal)
                    && FindFile(directory, "fuel-" + name, Path.GetRelativePath(directory, path)) is { } artifact)
                {
                    yield return artifact;
                }
            }
        }
    }

    private static Artifact? FindFile(string root, string id, string relative)
    {
        if (ResolveChild(root, relative) is not { } path)
        {
            return null;
        }

        var file = new FileInfo(path);
        return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint)
            ? new Artifact(id, Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'), file.Length, file.LastWriteTimeUtc, path)
            : null;
    }

    private static string? ResolveChild(string root, string relative)
    {
        if (Path.IsPathRooted(relative))
        {
            return null;
        }

        var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        if (parts.Length == 0 || parts.Any(part => part is "" or "." or ".."))
        {
            return null;
        }

        var path = root;
        foreach (var part in parts[..^1])
        {
            path = Path.Combine(path, part);
            if (!IsLocalDirectory(path))
            {
                return null;
            }
        }

        return Path.Combine(path, parts[^1]);
    }

    private static bool IsLocalDirectory(string path)
    {
        var directory = new DirectoryInfo(path);
        return directory.Exists && !directory.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    private sealed record Artifact(
        string Id,
        string RelativePath,
        long Bytes,
        DateTime LastModifiedUtc,
        [property: JsonIgnore] string FullPath);
}
