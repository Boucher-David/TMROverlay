using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.CarRadar;

internal static class CarRadarSettingsPreview
{
    private static readonly LiveSpatialCar[] ExampleCars =
    [
        ExampleCar(21, -2d, -0.2d, "#33CEFF"),
        ExampleCar(22, 2d, 0.2d, "#FFAA00")
    ];

    public static CarRadarRenderModel Create(OverlaySettings settings)
    {
        var visibility = settings.GetIntegerOption(
            OverlayOptionKeys.RadarVisibilitySeconds,
            CarRadarOverlayViewModel.DefaultRadarVisibilitySeconds,
            CarRadarOverlayViewModel.MinimumRadarVisibilitySeconds,
            CarRadarOverlayViewModel.MaximumRadarVisibilitySeconds);

        return CarRadarRenderModel.FromState(
            isAvailable: true,
            hasCarLeft: true,
            hasCarRight: true,
            ExampleCars,
            strongestMulticlassApproach: null,
            showMulticlassWarning: false,
            previewVisible: true,
            hasCurrentSignal: true,
            radarVisibilitySeconds: visibility);
    }

    private static LiveSpatialCar ExampleCar(int carIdx, double distance, double seconds, string color) => new(
        carIdx, LiveModelQuality.Reliable, LiveSignalEvidence.Reliable("settings-preview"),
        RelativeLaps: 0d, RelativeSeconds: seconds, RelativeMeters: distance,
        OverallPosition: null, ClassPosition: null, CarClass: null, TrackSurface: 3, OnPitRoad: false, CarClassColorHex: color);
}
