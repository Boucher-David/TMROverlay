namespace TmrOverlay.Core.History;

internal static class HistoricalDataVersions
{
    public const int SummaryVersion = 1;
    public const int CollectionModelVersion = 1;
    public const int AggregateVersionWithoutCaptureReceipts = 3;
    public const int AggregateVersion = 4;
    public const int CarRadarCalibrationAggregateVersion = 1;
    public const int AnalysisVersion = 1;

    public static bool SupportsAggregateVersion(int? version) =>
        version is AggregateVersionWithoutCaptureReceipts or AggregateVersion;
}
