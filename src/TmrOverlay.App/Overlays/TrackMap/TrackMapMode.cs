using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Settings;

namespace TmrOverlay.App.Overlays.TrackMap;

internal static class TrackMapModes
{
    public const string Track = "Track";
    public const string Rings = "Rings";
    public const string Rows = "Rows";

    public static readonly IReadOnlyList<string> Choices = [Track, Rings, Rows];

    public static string FromSettings(OverlaySettings? settings)
    {
        return settings?.GetStringOption(OverlayOptionKeys.TrackMapMode).Trim().ToLowerInvariant() switch
        {
            "rings" => Rings,
            "rows" => Rows,
            _ => Track
        };
    }

    public static void Save(OverlaySettings settings, string mode)
    {
        settings.SetStringOption(OverlayOptionKeys.TrackMapMode, mode.ToLowerInvariant());
    }
}
