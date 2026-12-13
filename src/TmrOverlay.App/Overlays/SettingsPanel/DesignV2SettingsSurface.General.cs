using System.Drawing;
using TmrOverlay.App.Overlays.Styling;
using TmrOverlay.App.Updates;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Settings;
using SettingsGeometry = TmrOverlay.App.Overlays.OverlayGeometryContractValues.SettingsGeometry;

namespace TmrOverlay.App.Overlays.SettingsPanel;

internal sealed partial class DesignV2SettingsSurface
{
    private static readonly string[] PreviewDescription =
    [
        "Uses deterministic mock telemetry for the selected session.",
        "Overlay visibility, session filters, positions, scale, and opacity stay normal.",
        "Hidden overlays stay hidden; Stream Chat is not forced open."
    ];

    private void BuildApplicationGeneralControls()
    {
        var unitsRow = DesignV2SettingsLayout.FieldRowBounds(
            DesignV2SettingsLayout.UnitsPanelBounds(),
            rowIndex: 0,
            SettingsGeometry.SegmentedRowWidth);
        AddDynamic(new V2ChoiceControl(
            DesignV2SettingsLayout.RightAlignedControlBounds(unitsRow, SettingsGeometry.SegmentedWidth, SettingsGeometry.SegmentedHeight),
            ["Metric", "Imperial"],
            string.Equals(_applicationSettings.General.UnitSystem, "Imperial", StringComparison.OrdinalIgnoreCase)
                ? "Imperial"
                : "Metric",
            selected =>
            {
                _applicationSettings.General.UnitSystem = selected;
                _callbacks.SaveAndApply();
                Invalidate();
            }));

        var preview = _callbacks.SessionPreviewSnapshot();
        AddDynamic(new V2ChoiceControl(
            DesignV2SettingsLayout.PreviewModeControlBounds(),
            ["Off", "Practice", "Quali", "Race"],
            PreviewChoiceLabel(preview.Mode),
            selected =>
            {
                _callbacks.SetSessionPreview(PreviewModeFromChoice(selected));
                RebuildDynamicControls();
                Invalidate();
            }));

        var update = _releaseUpdates.Snapshot();
        AddActionButton(DesignV2SettingsLayout.UpdatesCheckButtonBounds(), "Check", () => _callbacks.CheckForUpdatesAsync(), update.CanCheck);
        if (update.Status == ReleaseUpdateStatus.PendingRestart)
        {
            AddActionButton(DesignV2SettingsLayout.UpdatesPrimaryButtonBounds(), "Restart", _callbacks.RestartToApplyUpdate, update.CanRestartToApply);
        }
        else
        {
            AddActionButton(DesignV2SettingsLayout.UpdatesPrimaryButtonBounds(), "Install", () => _callbacks.DownloadAndPrepareUpdateAsync(), update.CanDownload);
        }
    }

    private void DrawApplicationGeneralPage(Graphics graphics)
    {
        var unitsPanel = DesignV2SettingsLayout.UnitsPanelBounds();
        var unitsRow = DesignV2SettingsLayout.FieldRowBounds(unitsPanel, 0, SettingsGeometry.SegmentedRowWidth);
        DrawPanel(graphics, unitsPanel, "Units");
        DrawText(graphics, "Measurement system", DesignV2SettingsLayout.FieldLabelBounds(unitsRow, 160), 13f, FontStyle.Regular, TextSecondary);

        var update = _releaseUpdates.Snapshot();
        var updatesPanel = DesignV2SettingsLayout.UpdatesPanelBounds();
        var updatesRow = DesignV2SettingsLayout.FieldRowBounds(updatesPanel, 0, SettingsGeometry.FieldRowDefaultWidth);
        DrawPanel(graphics, updatesPanel, "Updates");
        DrawText(graphics, "Status", DesignV2SettingsLayout.FieldLabelBounds(updatesRow, 70), 13f, FontStyle.Regular, TextSecondary);
        DrawText(
            graphics,
            ReleaseUpdateSupportText(update),
            DesignV2SettingsLayout.UpdatesStatusValueBounds(updatesRow),
            10f,
            FontStyle.Bold,
            ColorForReleaseUpdateStatus(update.Status),
            alignment: StringAlignment.Far);

        var preview = _callbacks.SessionPreviewSnapshot();
        var previewPanel = DesignV2SettingsLayout.PreviewPanelBounds();
        DrawPanel(graphics, previewPanel, "Show Preview");
        DrawText(graphics, "Session data", DesignV2SettingsLayout.PreviewSummaryLabelBounds(), 13f, FontStyle.Regular, TextSecondary);
        DrawText(
            graphics,
            preview.Active ? $"{PreviewDisplayName(preview.Mode)} preview active" : "Preview off",
            DesignV2SettingsLayout.PreviewSummaryValueBounds(250),
            12f,
            FontStyle.Bold,
            preview.Active ? Green : TextMuted);
        var previewBody = DesignV2SettingsLayout.PreviewBodyLineBounds(0, SettingsGeometry.PreviewBodyLineWidth);
        DrawBodyLines(
            graphics,
            PreviewDescription,
            previewBody.Left,
            previewBody.Top,
            SettingsGeometry.PreviewBodyLineWidth);
    }

    private static string PreviewChoiceLabel(string? mode)
    {
        return mode switch
        {
            nameof(OverlaySessionKind.Practice) => "Practice",
            nameof(OverlaySessionKind.Qualifying) => "Quali",
            nameof(OverlaySessionKind.Race) => "Race",
            _ => "Off"
        };
    }

    private static string PreviewDisplayName(string? mode)
    {
        return mode switch
        {
            nameof(OverlaySessionKind.Practice) => "Practice",
            nameof(OverlaySessionKind.Qualifying) => "Qualifying",
            nameof(OverlaySessionKind.Race) => "Race",
            _ => "Session"
        };
    }

    private static OverlaySessionKind? PreviewModeFromChoice(string selected)
    {
        return selected switch
        {
            "Practice" => OverlaySessionKind.Practice,
            "Quali" => OverlaySessionKind.Qualifying,
            "Race" => OverlaySessionKind.Race,
            _ => null
        };
    }

    private static string ReleaseUpdateSupportText(ReleaseUpdateSnapshot snapshot)
    {
        return snapshot.Status switch
        {
            ReleaseUpdateStatus.Disabled => "Disabled.",
            ReleaseUpdateStatus.NotInstalled => "Dev run.",
            ReleaseUpdateStatus.Idle => "Ready.",
            ReleaseUpdateStatus.Checking => "Checking...",
            ReleaseUpdateStatus.UpToDate => $"Current v{snapshot.CurrentVersion}.",
            ReleaseUpdateStatus.Available => $"v{snapshot.LatestVersion} available.",
            ReleaseUpdateStatus.Downloading => snapshot.DownloadProgressPercent is { } progress
                ? $"Downloading v{snapshot.LatestVersion}: {progress}%."
                : $"Downloading v{snapshot.LatestVersion}.",
            ReleaseUpdateStatus.PendingRestart => $"v{snapshot.LatestVersion} pending restart.",
            ReleaseUpdateStatus.Applying => ApplyingUpdateText(snapshot),
            ReleaseUpdateStatus.Failed => string.IsNullOrWhiteSpace(snapshot.LastError) ? "Check failed." : snapshot.LastError,
            _ => "Unknown."
        };
    }

    private static string ApplyingUpdateText(ReleaseUpdateSnapshot snapshot)
    {
        if (snapshot.LastApplyStartedAtUtc is not { } startedAtUtc)
        {
            return $"Restarting for v{snapshot.LatestVersion}.";
        }

        var elapsedSeconds = Math.Max(0, (int)Math.Round((DateTimeOffset.UtcNow - startedAtUtc).TotalSeconds));
        return elapsedSeconds < 15
            ? $"Restarting for v{snapshot.LatestVersion}."
            : $"Restart still waiting {elapsedSeconds}s.";
    }

    private static Color ColorForReleaseUpdateStatus(ReleaseUpdateStatus status)
    {
        return status switch
        {
            ReleaseUpdateStatus.Available or ReleaseUpdateStatus.PendingRestart => OverlayTheme.Colors.WarningText,
            ReleaseUpdateStatus.UpToDate => OverlayTheme.Colors.SuccessText,
            ReleaseUpdateStatus.Failed => OverlayTheme.Colors.ErrorText,
            ReleaseUpdateStatus.Checking or ReleaseUpdateStatus.Downloading or ReleaseUpdateStatus.Applying => OverlayTheme.Colors.InfoText,
            _ => TextMuted
        };
    }
}
