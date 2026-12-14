using System.Reflection;
using System.Text;
using TmrOverlay.Core.Analysis;
using TmrOverlay.Core.AppInfo;
using TmrOverlay.Core.History;
using Xunit;

namespace TmrOverlay.App.Tests.History;

public sealed class HistorySchemaCompatibilityTests
{
    private const string SchemaPath = "fixtures/data-contracts/v1.3.0/schemas/history.txt";

    private static readonly IReadOnlyDictionary<Type, string> TypeAliases = new Dictionary<Type, string>
    {
        [typeof(bool)] = "bool",
        [typeof(int)] = "int",
        [typeof(double)] = "double",
        [typeof(string)] = "string"
    };

    [Fact]
    public void DurableHistorySchema_HasExplicitCompatibilityReview()
    {
        var currentSchema = BuildSchemaSnapshot(
            typeof(HistoricalSessionSummary),
            typeof(HistoricalComboIdentity),
            typeof(HistoricalCarIdentity),
            typeof(HistoricalTrackIdentity),
            typeof(HistoricalSessionIdentity),
            typeof(HistoricalConditions),
            typeof(HistoricalSessionMetrics),
            typeof(HistoricalStintSummary),
            typeof(HistoricalPitStopSummary),
            typeof(HistoricalRadarCalibrationSummary),
            typeof(HistoricalRadarCalibrationMetric),
            typeof(HistoricalDataQuality),
            typeof(HistoricalSessionAggregate),
            typeof(HistoricalCarRadarCalibrationAggregate),
            typeof(HistoricalRadarCalibrationAggregate),
            typeof(RunningHistoricalMetric),
            typeof(PostRaceAnalysis));

        Assert.True(
            Normalize(ReadExpectedSchema()) == Normalize(currentSchema),
            "The durable history schema changed. Before updating this snapshot, decide whether the change needs a summaryVersion, collectionModelVersion, aggregateVersion, or analysisVersion bump; add or update migrations/backwards-compatible readers; update docs/history-data-evolution.md; then refresh this expected schema.");
    }

    private static string ReadExpectedSchema()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, SchemaPath);
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new FileNotFoundException("The versioned history schema fixture is missing.", SchemaPath);
    }

    private static string BuildSchemaSnapshot(params Type[] types)
    {
        var builder = new StringBuilder();
        foreach (var type in types)
        {
            builder.AppendLine(type.Name);
            foreach (var property in type
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(property => property.GetIndexParameters().Length == 0)
                .OrderBy(property => property.Name, StringComparer.Ordinal))
            {
                builder.Append("  ");
                builder.Append(property.Name);
                builder.Append(": ");
                builder.AppendLine(FormatType(property.PropertyType));
            }
        }

        return builder.ToString();
    }

    private static string FormatType(Type type)
    {
        var nullableInnerType = Nullable.GetUnderlyingType(type);
        if (nullableInnerType is not null)
        {
            return $"{FormatType(nullableInnerType)}?";
        }

        if (type.IsArray)
        {
            return $"{FormatType(type.GetElementType()!)}[]";
        }

        if (type.IsGenericType)
        {
            var typeName = type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)];
            return $"{typeName}<{string.Join(", ", type.GetGenericArguments().Select(FormatType))}>";
        }

        return TypeAliases.TryGetValue(type, out var alias)
            ? alias
            : type.Name;
    }

    private static string Normalize(string value)
    {
        return value.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    }
}
