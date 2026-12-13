using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Telemetry;

internal static class PostSessionEvidence
{
    public const string DirectoryName = "post-session";
    public const string SessionSummary = "session-summary.json";
    public const string RaceAnalysis = "post-race-analysis.json";
    public const string ArtifactStatus = "artifact-status.json";
    public const string TrackMap = "track-map-result.json";
    public const string Geometry = "track-map-geometry.json";
    public const string TireCrossover = "tire-crossover.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static TirePaceHistory LoadTirePaceHistory(string captureRoot, ILogger logger)
    {
        var history = new TirePaceHistory();
        if (!Directory.Exists(captureRoot))
        {
            return history;
        }

        foreach (var directory in Directory.EnumerateDirectories(captureRoot, "capture-*")
                     .OrderDescending(StringComparer.Ordinal).Take(32))
        {
            var path = Path.Combine(directory, DirectoryName, TireCrossover);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                using var stream = File.OpenRead(path);
                if (JsonSerializer.Deserialize<TireCrossoverSessionEvidence>(stream, JsonOptions) is { } evidence)
                {
                    history.Add(Path.GetFileName(directory), evidence);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                logger.LogWarning(exception, "Could not read tire pace evidence {Path}.", path);
            }
        }

        return history;
    }

    public static TResult? Read<TResult>(string captureDirectory, string name, ILogger logger)
        where TResult : class
    {
        var path = Path.Combine(captureDirectory, DirectoryName, name);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<TResult>(stream, JsonOptions);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(exception, "Could not read post-session evidence {Path}.", path);
            return null;
        }
    }

    public static void Save(string? captureDirectory, string name, object document, ILogger logger)
    {
        if (captureDirectory is null)
        {
            return;
        }

        var directory = Path.Combine(captureDirectory, DirectoryName);
        var destination = Path.Combine(directory, name);
        var temporary = $"{destination}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporary, JsonSerializer.Serialize(document, JsonOptions));
            File.Move(temporary, destination, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(exception, "Could not save post-session evidence {Artifact} for {CaptureDirectory}.",
                name, captureDirectory);
        }
    }
}
