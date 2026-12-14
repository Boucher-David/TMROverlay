using System.Text.Json;
using TmrOverlay.App.Overlays.BrowserSources;

namespace TmrOverlay.App.Overlays.PitWall;

internal static class PitWallBrowserSource
{
    public const string Id = "pit-wall";
    public const string PanelQuery = "pitWallPanel";
    public const string PanelsQuery = "pitWallPanels";
    public const string PanelCatalogueAsset = "pit-wall-panels.json";
    public const string Route = "/overlays/pit-wall";

    public static string WorkspaceUrl(string localhostPrefix) =>
        new Uri(new Uri(localhostPrefix), Route).AbsoluteUri;

    private static readonly Lazy<PanelCatalogue> Catalogue = new(() =>
        JsonSerializer.Deserialize<PanelCatalogue>(BrowserOverlayAssets.Contract(PanelCatalogueAsset),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidDataException("Missing Pit Wall panel catalogue."));

    public static Panel? FindPanel(string id, string overlayId) =>
        Catalogue.Value.Panels.FirstOrDefault(panel => panel.Id == id && panel.OverlayId == overlayId);

    public static IReadOnlyList<Panel> RequestedPanels(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var ids = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);
        return Catalogue.Value.Panels.Where(panel => panel.OverlayId is not null && ids.Contains(panel.Id)).ToArray();
    }

    private sealed record PanelCatalogue(Panel[] Panels);

    internal sealed record Panel(string Id, string? OverlayId, string? TrackMapMode, bool? FuelV2);

    public static BrowserOverlayPage Page { get; } = new(
        id: Id,
        title: "Pit Wall",
        canonicalRoute: Route,
        bodyClass: "pit-wall-page",
        renderWhenTelemetryUnavailable: true,
        refreshIntervalMilliseconds: 500,
        moduleAssetName: Id);
}
