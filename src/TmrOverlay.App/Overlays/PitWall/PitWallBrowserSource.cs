using TmrOverlay.App.Overlays.BrowserSources;

namespace TmrOverlay.App.Overlays.PitWall;

internal static class PitWallBrowserSource
{
    public const string Id = "pit-wall";
    public const string Route = "/overlays/pit-wall";

    public static BrowserOverlayPage Page { get; } = new(
        id: Id,
        title: "Pit Wall",
        canonicalRoute: Route,
        bodyClass: "pit-wall-page",
        renderWhenTelemetryUnavailable: true,
        refreshIntervalMilliseconds: 500,
        moduleAssetName: Id);
}
