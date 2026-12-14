using System.Drawing;
using TmrOverlay.App.Overlays.PitWall;

namespace TmrOverlay.App.Overlays.SettingsPanel;

internal sealed partial class DesignV2SettingsSurface
{
    private string PitWallUrl => PitWallBrowserSource.WorkspaceUrl(_localhostOverlayOptions.Prefix);

    private void BuildPitWallControls()
    {
        var bounds = DesignV2SettingsLayout.PitWallSourcePanelBounds();
        AddActionButton(DesignV2SettingsLayout.PitWallOpenButtonBounds(bounds), "Open", () => _callbacks.OpenBrowser?.Invoke(PitWallUrl));
        AddActionButton(DesignV2SettingsLayout.BrowserSourceCopyButtonBounds(bounds), "Copy URL", () => _callbacks.CopyTextToClipboard(PitWallUrl));
    }

    private void DrawPitWallPage(Graphics graphics)
    {
        var bounds = DesignV2SettingsLayout.PitWallSourcePanelBounds();
        DrawPanel(graphics, bounds, "Browser Source");
        DrawLocalhostBox(graphics, PitWallUrl, DesignV2SettingsLayout.BrowserSourceUrlBounds(bounds));
        var size = OverlayGeometryContracts.PitWall;
        DrawText(graphics, $"OBS size {size.SourceWidth} x {size.SourceHeight}",
            DesignV2SettingsLayout.BrowserSourceSizeBounds(bounds), 11f, FontStyle.Regular, TextDim);
    }
}
