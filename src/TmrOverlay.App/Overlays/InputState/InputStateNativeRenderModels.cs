using System.Drawing;
using TmrOverlay.App.Overlays.InputState;

namespace TmrOverlay.App.Overlays.DesignV2;

internal sealed record DesignV2InputsBody(
    double? Throttle,
    double? Brake,
    double? Clutch,
    double? SteeringWheelAngle,
    double? SpeedMetersPerSecond,
    int? Gear,
    string SpeedText,
    string GearText,
    string SteeringText,
    bool BrakeAbsActive,
    bool ShowThrottleTrace,
    bool ShowBrakeTrace,
    bool ShowClutchTrace,
    bool IsAvailable,
    bool ShowThrottle,
    bool ShowBrake,
    bool ShowClutch,
    bool ShowSteering,
    bool ShowGear,
    bool ShowSpeed,
    bool HasGraph,
    bool HasRail,
    bool HasContent,
    IReadOnlyList<InputStateTracePoint> Trace) : DesignV2Body;

internal sealed record DesignV2InputRailLayout(
    IReadOnlyList<DesignV2InputRailItem> Items);

internal sealed record DesignV2InputRailItem(
    DesignV2InputRailItemKind Kind,
    RectangleF Bounds);

internal enum DesignV2InputRailItemKind
{
    Throttle,
    Brake,
    Clutch,
    SteeringWheel,
    Gear,
    Speed
}
