using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.CarRadar;

internal readonly record struct CarRadarPaintInput(
    string? SourceId,
    long TelemetrySequence,
    int SessionTick,
    int SessionInfoUpdate,
    int? SdkCarLeftRight,
    int? PlayerCarIdx,
    int? FocusCarIdx);

internal readonly record struct CarRadarPaintEvidence(
    CarRadarPaintInput Input,
    DateTimeOffset PaintedAtUtc,
    bool Drawn,
    bool Preview,
    bool HasCarLeft,
    bool HasCarRight,
    double SurfaceAlpha,
    int DeviceDpi,
    int ClientWidth,
    int ClientHeight,
    float RenderScale,
    IReadOnlyList<CarRadarRenderRectangle> Cars,
    IReadOnlyList<CarRadarRenderText> Labels,
    CarRadarRenderArc? MulticlassArc,
    LiveMulticlassApproach? MulticlassApproach);
