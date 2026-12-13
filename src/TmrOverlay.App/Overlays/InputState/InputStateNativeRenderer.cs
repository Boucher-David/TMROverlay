using System.Drawing;
using System.Drawing.Drawing2D;
using TmrOverlay.App.Overlays.DesignV2;
using TmrOverlay.App.Overlays.Styling;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;
using InputGeometry = TmrOverlay.App.Overlays.OverlayGeometryContractValues.InputState;
using static TmrOverlay.App.Overlays.DesignV2.DesignV2RenderPrimitives;

namespace TmrOverlay.App.Overlays.InputState;

internal sealed class InputStateNativeRenderer(string fontFamily)
{
    private const float InputGraphMinimumWidth = InputGeometry.GraphMinimumWidth;
    private const float InputGraphRailGap = InputGeometry.GraphRailGap;
    private const float InputRailMinimumWidth = InputGeometry.RailMinimumWidth;
    private const float InputRailMaximumWidth = InputGeometry.RailMaximumWidth;

    private static Color Surface => OverlayTheme.DesignV2.Surface;
    private static Color SurfaceInset => OverlayTheme.DesignV2.SurfaceInset;
    private static Color SurfaceRaised => OverlayTheme.DesignV2.SurfaceRaised;
    private static Color BorderMuted => OverlayTheme.DesignV2.BorderMuted;
    private static Color TextPrimary => OverlayTheme.DesignV2.TextPrimary;
    private static Color TextSecondary => OverlayTheme.DesignV2.TextSecondary;
    private static Color TextMuted => OverlayTheme.DesignV2.TextMuted;
    private static Color Cyan => OverlayTheme.DesignV2.Cyan;
    private static Color Magenta => OverlayTheme.DesignV2.Magenta;
    private static Color Amber => OverlayTheme.DesignV2.Amber;
    private static Color Green => OverlayTheme.DesignV2.Green;
    private static Color Error => OverlayTheme.DesignV2.Error;

    private readonly List<InputStateTracePoint> _trace = [];

    public DesignV2OverlayModel BuildModel(
        LiveTelemetrySnapshot snapshot, DateTimeOffset now, string unitSystem, OverlaySettings settings)
    {
        var inputModel = InputStateRenderModelBuilder.Build(snapshot, now, unitSystem, settings, _trace);
        return new DesignV2OverlayModel(
            "Inputs",
            inputModel.Status,
            inputModel.Source,
            EvidenceFor(inputModel.Tone),
            InputsBodyFrom(inputModel),
            ShouldRender: inputModel.HasContent);
    }

    private static DesignV2InputsBody InputsBodyFrom(InputStateRenderModel inputModel)
    {
        return new DesignV2InputsBody(
            inputModel.Throttle,
            inputModel.Brake,
            inputModel.Clutch,
            inputModel.SteeringWheelAngle,
            inputModel.SpeedMetersPerSecond,
            inputModel.Gear,
            inputModel.SpeedText,
            inputModel.GearText,
            inputModel.SteeringText,
            inputModel.BrakeAbsActive,
            inputModel.ShowThrottleTrace,
            inputModel.ShowBrakeTrace,
            inputModel.ShowClutchTrace,
            inputModel.IsAvailable,
            inputModel.ShowThrottle,
            inputModel.ShowBrake,
            inputModel.ShowClutch,
            inputModel.ShowSteering,
            inputModel.ShowGear,
            inputModel.ShowSpeed,
            inputModel.HasGraph,
            inputModel.HasRail,
            inputModel.HasContent,
            inputModel.Trace);
    }

    public static DesignV2LayoutBody BuildLayout(RectangleF content, DesignV2InputsBody body)
    {
        var layout = Measure(content, body);
        var inputItems = layout.RailItems
            .Select(item => new DesignV2LayoutInputItem(item.Kind.ToString(), LayoutRect(item.Bounds))
            {
                Label = InputRailLabel(body, item.Kind),
                Text = InputRailText(body, item.Kind)
            })
            .ToArray();

        return new DesignV2LayoutBody("inputs", LayoutRect(content))
        {
            Inputs = new DesignV2LayoutInputs(
                body.HasContent,
                body.IsAvailable,
                LayoutRect(layout.Graph),
                LayoutRect(layout.Rail),
                layout.RailWidth,
                body.Trace.Count,
                inputItems)
            {
                SampleIntervalMilliseconds = InputStateRenderModelBuilder.RefreshIntervalMilliseconds,
                MaximumTracePoints = InputStateRenderModelBuilder.MaximumTracePoints,
                TraceSeries = BuildInputTraceLayouts(layout.Graph, body),
                GridLines = BuildInputGridLines(layout.Graph)
            }
        };
    }

    private static InputStateLayout Measure(RectangleF content, DesignV2InputsBody body)
    {
        var railWidth = InputRailWidth(content, body.HasGraph, body.HasRail);
        RectangleF? graph = body.HasGraph
            ? new RectangleF(
                content.Left,
                content.Top,
                InputGraphWidth(content, railWidth, body.HasRail),
                Math.Max(40, content.Height))
            : null;
        if (!body.HasRail)
        {
            return new InputStateLayout(graph, null, railWidth, []);
        }

        var railLeft = graph is { } railGraph
            ? railGraph.Right + InputGraphRailGap
            : content.Left + (content.Width - railWidth) / 2f;
        var rail = new RectangleF(railLeft, content.Top, railWidth, content.Height);
        var items = BuildInputRailLayout(
            InputRailContentBounds(rail),
            body.ShowThrottle,
            body.ShowBrake,
            body.ShowClutch,
            body.ShowSteering,
            body.ShowGear,
            body.ShowSpeed).Items;
        return new InputStateLayout(graph, rail, railWidth, items);
    }

    private static string InputRailLabel(DesignV2InputsBody body, DesignV2InputRailItemKind kind)
    {
        return kind switch
        {
            DesignV2InputRailItemKind.Throttle => "THR",
            DesignV2InputRailItemKind.Brake => body.BrakeAbsActive ? "ABS" : "BRK",
            DesignV2InputRailItemKind.Clutch => "CLT",
            DesignV2InputRailItemKind.SteeringWheel => "WHEEL",
            DesignV2InputRailItemKind.Gear => "GEAR",
            DesignV2InputRailItemKind.Speed => "SPD",
            _ => kind.ToString()
        };
    }

    private static string InputRailText(DesignV2InputsBody body, DesignV2InputRailItemKind kind)
    {
        var label = InputRailLabel(body, kind);
        var value = kind switch
        {
            DesignV2InputRailItemKind.Throttle => FormatPercent(body.Throttle),
            DesignV2InputRailItemKind.Brake => FormatPercent(body.Brake),
            DesignV2InputRailItemKind.Clutch => FormatPercent(body.Clutch),
            DesignV2InputRailItemKind.SteeringWheel => body.SteeringText,
            DesignV2InputRailItemKind.Gear => body.GearText,
            DesignV2InputRailItemKind.Speed => body.SpeedText,
            _ => string.Empty
        };
        return string.IsNullOrWhiteSpace(value) ? label : $"{label} {value}";
    }

    private static IReadOnlyList<DesignV2LayoutInputTraceSeries> BuildInputTraceLayouts(RectangleF? graph, DesignV2InputsBody body)
    {
        if (graph is not { } graphRect)
        {
            return [];
        }

        var series = new List<DesignV2LayoutInputTraceSeries>();
        AddTrace(body.ShowThrottleTrace, "throttle", Green, point => point.Throttle);
        AddTrace(body.ShowBrakeTrace, "brake", Error, point => point.Brake);
        AddTrace(body.ShowClutchTrace, "clutch", Cyan, point => point.Clutch);
        if (body.ShowBrakeTrace && body.Trace.Count >= 2)
        {
            var absSegments = new List<DesignV2LayoutTraceCurveSegment>();
            for (var index = 1; index < body.Trace.Count; index++)
            {
                if (!body.Trace[index].BrakeAbsActive)
                {
                    continue;
                }

                var start = InputTracePoint(body.Trace[index - 1].Brake, index - 1, body.Trace.Count, graphRect);
                var end = InputTracePoint(body.Trace[index].Brake, index, body.Trace.Count, graphRect);
                absSegments.Add(new DesignV2LayoutTraceCurveSegment(start, start, end, end));
            }

            if (absSegments.Count > 0)
            {
                series.Add(new DesignV2LayoutInputTraceSeries("brake-abs", ColorHex(Amber), 3f)
                {
                    Curves = absSegments
                });
            }
        }

        return series;

        void AddTrace(bool enabled, string kind, Color color, Func<InputStateTracePoint, double> select)
        {
            if (!enabled)
            {
                return;
            }

            if (body.Trace.Count < 2)
            {
                var y = graphRect.Top + graphRect.Height / 2f;
                var start = LayoutPoint(graphRect.Left + 8f, y);
                var end = LayoutPoint(graphRect.Right - 8f, y);
                series.Add(new DesignV2LayoutInputTraceSeries(kind, ColorHex(Color.FromArgb(60, color)), 2f)
                {
                    Curves = [new DesignV2LayoutTraceCurveSegment(start, start, end, end)]
                });
                return;
            }

            var points = body.Trace
                .Select((point, index) => InputTracePoint(select(point), index, body.Trace.Count, graphRect))
                .ToArray();
            series.Add(new DesignV2LayoutInputTraceSeries(kind, ColorHex(color), 2f)
            {
                Points = points,
                Curves = BuildSmoothTraceCurves(points)
            });
        }
    }

    private static IReadOnlyList<DesignV2LayoutLine> BuildInputGridLines(RectangleF? graph)
    {
        if (graph is not { } graphRect)
        {
            return [];
        }

        var lines = new List<DesignV2LayoutLine>();
        for (var step = 1; step < 4; step++)
        {
            var y = graphRect.Top + graphRect.Height * step / 4f;
            lines.Add(new DesignV2LayoutLine(
                "input-grid",
                LayoutPoint(graphRect.Left, y),
                LayoutPoint(graphRect.Right, y))
            {
                Color = ColorHex(Color.FromArgb(46, TextMuted)),
                StrokeWidth = 1f
            });
        }

        return lines;
    }

    private static DesignV2LayoutPoint InputTracePoint(double value, int index, int count, RectangleF rect)
    {
        return LayoutPoint(
            rect.Left + index / (float)Math.Max(1, count - 1) * rect.Width,
            rect.Bottom - (float)Math.Clamp(value, 0d, 1d) * rect.Height);
    }

    private static IReadOnlyList<DesignV2LayoutTraceCurveSegment> BuildSmoothTraceCurves(IReadOnlyList<DesignV2LayoutPoint> points)
    {
        if (points.Count < 2)
        {
            return [];
        }

        var curves = new List<DesignV2LayoutTraceCurveSegment>();
        for (var index = 0; index < points.Count - 1; index++)
        {
            var p0 = index == 0 ? points[index] : points[index - 1];
            var p1 = points[index];
            var p2 = points[index + 1];
            var p3 = index + 2 < points.Count ? points[index + 2] : p2;
            var control1 = LayoutPoint(
                p1.X + (p2.X - p0.X) / 6f,
                ClampSmoothInputControlY(p1.Y + (p2.Y - p0.Y) / 6f, p1.Y, p2.Y));
            var control2 = LayoutPoint(
                p2.X - (p3.X - p1.X) / 6f,
                ClampSmoothInputControlY(p2.Y - (p3.Y - p1.Y) / 6f, p1.Y, p2.Y));
            curves.Add(new DesignV2LayoutTraceCurveSegment(p1, control1, control2, p2));
        }

        return curves;
    }

    public void Draw(Graphics graphics, RectangleF rect, DesignV2InputsBody body)
    {
        FillRounded(graphics, rect, 8, Surface, Color.FromArgb(235, Cyan));

        using (var accent = new SolidBrush(Magenta))
        {
            graphics.FillRectangle(accent, rect.Left, rect.Top + 7, 3, Math.Max(1, rect.Height - 14));
        }

        var content = ContentBounds(rect);
        if (!body.HasContent)
        {
            using var waitingFont = FontOf(11, FontStyle.Bold);
            DrawText(graphics, "no input content enabled", waitingFont, TextMuted, content, ContentAlignment.MiddleCenter);
            return;
        }

        var layout = Measure(content, body);
        var graph = layout.Graph;
        if (graph is { } graphRect)
        {
            FillRounded(graphics, graphRect, 5, SurfaceInset, BorderMuted);
            DrawInputGrid(graphics, graphRect);
        }

        if (body.ShowThrottleTrace && graph is { } throttleGraph)
        {
            DrawInputTrace(graphics, body.Trace, throttleGraph, Green, point => point.Throttle);
        }
        if (body.ShowBrakeTrace && graph is { } brakeGraph)
        {
            DrawInputTrace(graphics, body.Trace, brakeGraph, Error, point => point.Brake);
            DrawInputAbsTrace(graphics, body.Trace, brakeGraph);
        }
        if (body.ShowClutchTrace && graph is { } clutchGraph)
        {
            DrawInputTrace(graphics, body.Trace, clutchGraph, Cyan, point => point.Clutch);
        }
        if (graph is { } waitingGraph && body.Trace.Count < 2 && !body.IsAvailable)
        {
            using var waitingFont = FontOf(11, FontStyle.Bold);
            DrawText(graphics, "waiting for inputs", waitingFont, TextMuted, waitingGraph, ContentAlignment.MiddleCenter);
        }

        if (layout.Rail is { } rail)
        {
            FillRounded(graphics, rail, 5, SurfaceRaised, BorderMuted);
            DrawInputRail(graphics, body, layout.RailItems);
        }
    }

    private static void DrawInputGrid(Graphics graphics, RectangleF rect)
    {
        using var pen = new Pen(Color.FromArgb(46, TextMuted), 1);
        for (var step = 1; step < 4; step++)
        {
            var y = rect.Top + rect.Height * step / 4f;
            graphics.DrawLine(pen, rect.Left, y, rect.Right, y);
        }
    }

    private static void DrawInputTrace(
        Graphics graphics,
        IReadOnlyList<InputStateTracePoint> trace,
        RectangleF rect,
        Color color,
        Func<InputStateTracePoint, double> select)
    {
        if (trace.Count < 2)
        {
            using var waitingPen = new Pen(Color.FromArgb(60, color), 2);
            graphics.DrawLine(waitingPen, rect.Left + 8, rect.Top + rect.Height / 2f, rect.Right - 8, rect.Top + rect.Height / 2f);
            return;
        }

        using var pen = new Pen(color, 2)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        var points = trace.Select((point, index) => new PointF(
            rect.Left + index / (float)Math.Max(1, trace.Count - 1) * rect.Width,
            rect.Bottom - (float)Math.Clamp(select(point), 0d, 1d) * rect.Height)).ToArray();
        if (points.Length > 1)
        {
            using var path = SmoothInputTracePath(points);
            graphics.DrawPath(pen, path);
        }
    }

    private static GraphicsPath SmoothInputTracePath(IReadOnlyList<PointF> points)
    {
        var path = new GraphicsPath();
        path.StartFigure();
        for (var index = 0; index < points.Count - 1; index++)
        {
            var p0 = index == 0 ? points[index] : points[index - 1];
            var p1 = points[index];
            var p2 = points[index + 1];
            var p3 = index + 2 < points.Count ? points[index + 2] : p2;
            var control1 = new PointF(
                p1.X + (p2.X - p0.X) / 6f,
                ClampSmoothInputControlY(p1.Y + (p2.Y - p0.Y) / 6f, p1.Y, p2.Y));
            var control2 = new PointF(
                p2.X - (p3.X - p1.X) / 6f,
                ClampSmoothInputControlY(p2.Y - (p3.Y - p1.Y) / 6f, p1.Y, p2.Y));
            path.AddBezier(p1, control1, control2, p2);
        }

        return path;
    }

    private static float ClampSmoothInputControlY(float value, float segmentStartY, float segmentEndY)
    {
        var min = Math.Min(segmentStartY, segmentEndY);
        var max = Math.Max(segmentStartY, segmentEndY);
        return Math.Clamp(value, min, max);
    }

    private static void DrawInputAbsTrace(Graphics graphics, IReadOnlyList<InputStateTracePoint> trace, RectangleF rect)
    {
        if (trace.Count < 2)
        {
            return;
        }

        using var pen = new Pen(Amber, 3)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        for (var index = 1; index < trace.Count; index++)
        {
            if (!trace[index].BrakeAbsActive)
            {
                continue;
            }

            var previous = trace[index - 1];
            var current = trace[index];
            var x1 = rect.Left + (index - 1) / (float)Math.Max(1, trace.Count - 1) * rect.Width;
            var x2 = rect.Left + index / (float)Math.Max(1, trace.Count - 1) * rect.Width;
            var y1 = rect.Bottom - (float)Math.Clamp(previous.Brake, 0d, 1d) * rect.Height;
            var y2 = rect.Bottom - (float)Math.Clamp(current.Brake, 0d, 1d) * rect.Height;
            graphics.DrawLine(pen, x1, y1, x2, y2);
        }
    }

    private void DrawInputRail(
        Graphics graphics, DesignV2InputsBody body, IReadOnlyList<DesignV2InputRailItem> items)
    {
        foreach (var item in items)
        {
            switch (item.Kind)
            {
                case DesignV2InputRailItemKind.Throttle:
                    DrawInputBar(graphics, InputRailLabel(body, item.Kind), body.Throttle, Green, item.Bounds);
                    break;
                case DesignV2InputRailItemKind.Brake:
                    DrawInputBar(graphics, InputRailLabel(body, item.Kind), body.Brake, body.BrakeAbsActive ? Amber : Error, item.Bounds);
                    break;
                case DesignV2InputRailItemKind.Clutch:
                    DrawInputBar(graphics, InputRailLabel(body, item.Kind), body.Clutch, Cyan, item.Bounds);
                    break;
                case DesignV2InputRailItemKind.SteeringWheel:
                    DrawInputWheel(graphics, body.SteeringWheelAngle, body.SteeringText, item.Bounds);
                    break;
                case DesignV2InputRailItemKind.Gear:
                    DrawInputReadout(graphics, InputRailLabel(body, item.Kind), body.GearText, item.Bounds);
                    break;
                case DesignV2InputRailItemKind.Speed:
                    DrawInputReadout(graphics, InputRailLabel(body, item.Kind), body.SpeedText, item.Bounds);
                    break;
            }
        }
    }

    internal static DesignV2InputRailLayout BuildInputRailLayout(
        RectangleF rect,
        bool showThrottle,
        bool showBrake,
        bool showClutch,
        bool showSteering,
        bool showGear,
        bool showSpeed)
    {
        var items = new List<DesignV2InputRailItem>();
        var compact = rect.Height < 190f;
        var barHeight = compact ? 16f : 27f;
        var barGap = compact ? 2f : 11f;
        var readoutHeight = compact ? 16f : 20f;
        var readoutGap = compact ? 2f : 8f;
        var readoutKinds = new List<DesignV2InputRailItemKind>();
        if (showGear)
        {
            readoutKinds.Add(DesignV2InputRailItemKind.Gear);
        }

        if (showSpeed)
        {
            readoutKinds.Add(DesignV2InputRailItemKind.Speed);
        }

        var readoutReserve = readoutKinds.Count == 0
            ? 0f
            : readoutKinds.Count * readoutHeight + Math.Max(0, readoutKinds.Count - 1) * readoutGap;
        var y = rect.Top;
        AddBar(showThrottle, DesignV2InputRailItemKind.Throttle);
        AddBar(showBrake, DesignV2InputRailItemKind.Brake);
        AddBar(showClutch, DesignV2InputRailItemKind.Clutch);

        if (showSteering)
        {
            var readoutGapReserve = readoutReserve > 0f ? compact ? 2f : 8f : 0f;
            var wheelBottom = rect.Bottom - readoutReserve - readoutGapReserve;
            var wheelAvailable = wheelBottom - y;
            var minimumWheelHeight = compact ? 8f : 24f;
            if (wheelAvailable >= minimumWheelHeight)
            {
                var wheelHeight = Math.Min(compact ? 43f : 78f, Math.Max(minimumWheelHeight, wheelAvailable));
                items.Add(new DesignV2InputRailItem(
                    DesignV2InputRailItemKind.SteeringWheel,
                    new RectangleF(rect.Left, y, rect.Width, wheelHeight)));
            }
        }

        if (readoutKinds.Count > 0)
        {
            var readoutTop = Math.Max(rect.Top, rect.Bottom - readoutReserve);
            for (var index = 0; index < readoutKinds.Count; index++)
            {
                items.Add(new DesignV2InputRailItem(
                    readoutKinds[index],
                    new RectangleF(
                        rect.Left,
                        readoutTop + index * (readoutHeight + readoutGap),
                        rect.Width,
                        readoutHeight)));
            }
        }

        return new DesignV2InputRailLayout(items);

        void AddBar(bool enabled, DesignV2InputRailItemKind kind)
        {
            if (!enabled)
            {
                return;
            }

            items.Add(new DesignV2InputRailItem(kind, new RectangleF(rect.Left, y, rect.Width, barHeight)));
            y += barHeight + barGap;
        }
    }

    private void DrawInputBar(Graphics graphics, string label, double? value, Color color, RectangleF rect)
    {
        using var font = FontOf(9.5f, FontStyle.Bold);
        using var valueFont = FontOf(8.5f, FontStyle.Bold);
        DrawText(graphics, label, font, TextMuted, new RectangleF(rect.Left, rect.Top + 3, 42, 14));
        var bar = new RectangleF(rect.Left + 48, rect.Top + 5, Math.Max(8, rect.Width - 48), 12);
        FillRounded(graphics, bar, 6, SurfaceRaised, null);
        var fill = new RectangleF(bar.Left, bar.Top, bar.Width * (float)Math.Clamp(value ?? 0d, 0d, 1d), bar.Height);
        FillRounded(graphics, fill, 6, color, null);
        DrawText(graphics, FormatPercent(value), valueFont, TextMuted, new RectangleF(bar.Left, bar.Bottom + 1, bar.Width, 11), ContentAlignment.MiddleRight);
    }

    private void DrawInputReadout(Graphics graphics, string label, string value, RectangleF rect)
    {
        using var labelFont = FontOf(8.5f, FontStyle.Bold);
        using var valueFont = FontOf(12.5f, FontStyle.Bold);
        DrawText(graphics, label, labelFont, TextMuted, new RectangleF(rect.Left, rect.Top + 3, 42, 14));
        DrawText(graphics, value, valueFont, TextPrimary, new RectangleF(rect.Left + 50, rect.Top, rect.Width - 50, 18), ContentAlignment.MiddleRight);
    }

    private void DrawInputWheel(Graphics graphics, double? angleRadians, string angleText, RectangleF rect)
    {
        using var labelFont = FontOf(8.5f, FontStyle.Bold);
        using var valueFont = FontOf(10.5f, FontStyle.Bold);
        DrawText(graphics, "WHEEL", labelFont, TextMuted, new RectangleF(rect.Left, rect.Top, 54, 14));
        DrawText(graphics, angleText, valueFont, TextPrimary, new RectangleF(rect.Left + 58, rect.Top - 1, rect.Width - 58, 16), ContentAlignment.MiddleRight);

        var compact = rect.Height < 48f;
        var wheelTopOffset = compact ? 18f : 20f;
        var wheelVerticalInset = compact ? 20f : 22f;
        var wheelSlot = new RectangleF(
            rect.Left + 2,
            rect.Top + wheelTopOffset,
            Math.Max(1, rect.Width - 4),
            Math.Max(1, rect.Height - wheelVerticalInset));
        var diameter = Math.Max(8, Math.Min(wheelSlot.Width, wheelSlot.Height) - 4);
        var wheel = new RectangleF(
            wheelSlot.Left + (wheelSlot.Width - diameter) / 2f,
            wheelSlot.Top + (wheelSlot.Height - diameter) / 2f,
            diameter,
            diameter);
        using var ringPen = new Pen(TextSecondary, 3.4f);
        graphics.DrawEllipse(ringPen, wheel);
        var center = new PointF(wheel.Left + wheel.Width / 2f, wheel.Top + wheel.Height / 2f);
        var angle = (float)(InputStateRenderModelBuilder.VisualSteeringWheelAngle(angleRadians) ?? 0d);
        using var spokePen = new Pen(Cyan, 3f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        foreach (var spokeAngle in new[] { -Math.PI / 2d, Math.PI / 6d, Math.PI * 5d / 6d })
        {
            var combined = spokeAngle + angle;
            var end = new PointF(
                center.X + (float)Math.Cos(combined) * wheel.Width * 0.34f,
                center.Y + (float)Math.Sin(combined) * wheel.Height * 0.34f);
            graphics.DrawLine(spokePen, center, end);
        }
    }

    public static RectangleF ContentBounds(RectangleF rect)
    {
        return new RectangleF(
            rect.Left + 16,
            rect.Top + 12,
            Math.Max(1, rect.Width - 32),
            Math.Max(1, rect.Height - 26));
    }

    private static float InputRailWidth(RectangleF content, bool hasGraph, bool hasRail)
    {
        if (!hasRail)
        {
            return 0f;
        }

        if (!hasGraph)
        {
            return Math.Min(240f, Math.Max(1f, content.Width));
        }

        var preferred = Math.Min(InputRailMaximumWidth, Math.Max(136f, content.Width * 0.40f));
        var maxWidthThatFits = Math.Max(0f, content.Width - InputGraphMinimumWidth - InputGraphRailGap);
        if (maxWidthThatFits >= InputRailMinimumWidth)
        {
            return Math.Min(preferred, maxWidthThatFits);
        }

        return Math.Max(1f, maxWidthThatFits);
    }

    private static RectangleF InputRailContentBounds(RectangleF rail)
    {
        var verticalInset = rail.Height < 150f ? 0f : 8f;
        return new RectangleF(
            rail.Left + 8f,
            rail.Top + verticalInset,
            Math.Max(1f, rail.Width - 16f),
            Math.Max(1f, rail.Height - verticalInset * 2f));
    }

    private static float InputGraphWidth(RectangleF content, float railWidth, bool hasRail)
    {
        var availableWidth = content.Width - railWidth - (hasRail ? InputGraphRailGap : 0f);
        return Math.Max(1f, availableWidth);
    }

    private static string FormatPercent(double? value)
    {
        return value is { } number && double.IsFinite(number)
            ? $"{Math.Round(Math.Clamp(number, 0d, 1d) * 100d):0}%"
            : "--";
    }

    private Font FontOf(float size, FontStyle style)
    {
        return CreateFont(fontFamily, size, style);
    }

    private readonly record struct InputStateLayout(
        RectangleF? Graph,
        RectangleF? Rail,
        float RailWidth,
        IReadOnlyList<DesignV2InputRailItem> RailItems);
}
