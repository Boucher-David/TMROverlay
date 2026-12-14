using System.Drawing;
using System.Drawing.Drawing2D;
using static TmrOverlay.App.Overlays.DesignV2.DesignV2RenderPrimitives;

namespace TmrOverlay.App.Overlays.TrackMap;

internal static class TrackMapNativeRenderer
{
    public static void Draw(Graphics graphics, RectangleF rect, TrackMapRenderModel model, Func<float, FontStyle, Font> fontOf)
    {
        var size = Math.Max(20, Math.Min(rect.Width, rect.Height));
        var target = new RectangleF(
            rect.Left + (rect.Width - size) / 2f,
            rect.Top + (rect.Height - size) / 2f,
            size,
            size);
        var scaleX = target.Width / (float)Math.Max(1d, model.Width);
        var scaleY = target.Height / (float)Math.Max(1d, model.Height);

        foreach (var primitive in model.Primitives)
        {
            DrawTrackMapPrimitive(graphics, target, primitive, scaleX, scaleY);
        }

        foreach (var marker in model.Markers)
        {
            DrawTrackMapMarker(graphics, target, marker, scaleX, scaleY, fontOf);
        }

        foreach (var marker in model.Markers)
        {
            if (marker.PenaltyBadge is { } badge)
            {
                DrawPenaltyBadge(graphics, target, badge, scaleX, scaleY, fontOf);
            }
        }

        DrawPitRejoin(graphics, target, model.PitRejoin, scaleX, scaleY);

        foreach (var label in model.Labels ?? [])
        {
            var bounds = label.Bounds;
            using var font = fontOf((float)label.FontSize * Math.Min(scaleX, scaleY), label.Bold ? FontStyle.Bold : FontStyle.Regular);
            DrawText(graphics, label.Text, font, RenderTrackMapColor(label.Color),
                ScaleRect(target, bounds.X, bounds.Y, bounds.Width, bounds.Height, scaleX, scaleY),
                label.Alignment == "left" ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleCenter);
        }
    }

    internal static void DrawPitRejoin(Graphics graphics, RectangleF target,
        TrackMapPitRejoinRenderModel? rejoin, float scaleX = 1f, float scaleY = 1f)
    {
        if (rejoin is null)
        {
            return;
        }

        foreach (var primitive in rejoin.Primitives)
        {
            DrawTrackMapPrimitive(graphics, target, primitive, scaleX, scaleY);
        }
    }

    private static void DrawTrackMapPrimitive(
        Graphics graphics,
        RectangleF target,
        TrackMapRenderPrimitive primitive,
        float scaleX,
        float scaleY)
    {
        switch (primitive.Kind)
        {
            case "ellipse":
                DrawTrackMapEllipsePrimitive(graphics, target, primitive, scaleX, scaleY);
                return;
            case "arc":
                DrawTrackMapArcPrimitive(graphics, target, primitive, scaleX, scaleY);
                return;
            case "line":
                DrawTrackMapLinePrimitive(graphics, target, primitive, scaleX, scaleY);
                return;
            default:
                DrawTrackMapPathPrimitive(graphics, target, primitive, scaleX, scaleY);
                return;
        }
    }

    private static void DrawTrackMapPathPrimitive(
        Graphics graphics,
        RectangleF target,
        TrackMapRenderPrimitive primitive,
        float scaleX,
        float scaleY)
    {
        if (primitive.Points.Count < 2)
        {
            return;
        }

        using var path = new GraphicsPath();
        var previous = ScalePoint(target, primitive.Points[0], scaleX, scaleY);
        for (var index = 1; index < primitive.Points.Count; index++)
        {
            var current = ScalePoint(target, primitive.Points[index], scaleX, scaleY);
            path.AddLine(previous, current);
            previous = current;
        }

        if (primitive.Closed)
        {
            path.CloseFigure();
        }

        if (primitive.Fill is { } fill)
        {
            using var brush = new SolidBrush(RenderTrackMapColor(fill));
            graphics.FillPath(brush, path);
        }

        if (primitive.Stroke is { } stroke && primitive.StrokeWidth > 0d)
        {
            using var pen = new Pen(RenderTrackMapColor(stroke), Math.Max(1f, (float)primitive.StrokeWidth * Math.Min(scaleX, scaleY)))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            graphics.DrawPath(pen, path);
        }
    }

    private static void DrawTrackMapEllipsePrimitive(
        Graphics graphics,
        RectangleF target,
        TrackMapRenderPrimitive primitive,
        float scaleX,
        float scaleY)
    {
        if (primitive.Rect is not { } rect)
        {
            return;
        }

        var scaled = ScaleRect(target, rect.X, rect.Y, rect.Width, rect.Height, scaleX, scaleY);
        if (primitive.Fill is { } fill)
        {
            using var brush = new SolidBrush(RenderTrackMapColor(fill));
            graphics.FillEllipse(brush, scaled);
        }

        if (primitive.Stroke is { } stroke && primitive.StrokeWidth > 0d)
        {
            using var pen = new Pen(RenderTrackMapColor(stroke), Math.Max(1f, (float)primitive.StrokeWidth * Math.Min(scaleX, scaleY)))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            graphics.DrawEllipse(pen, scaled);
        }
    }

    private static void DrawTrackMapArcPrimitive(
        Graphics graphics,
        RectangleF target,
        TrackMapRenderPrimitive primitive,
        float scaleX,
        float scaleY)
    {
        if (primitive.Rect is not { } rect || primitive.Stroke is not { } stroke)
        {
            return;
        }

        using var pen = new Pen(RenderTrackMapColor(stroke), Math.Max(1f, (float)primitive.StrokeWidth * Math.Min(scaleX, scaleY)))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        graphics.DrawArc(
            pen,
            ScaleRect(target, rect.X, rect.Y, rect.Width, rect.Height, scaleX, scaleY),
            (float)primitive.StartDegrees,
            (float)primitive.SweepDegrees);
    }

    private static void DrawTrackMapLinePrimitive(
        Graphics graphics,
        RectangleF target,
        TrackMapRenderPrimitive primitive,
        float scaleX,
        float scaleY)
    {
        if (primitive.Points.Count < 2 || primitive.Stroke is not { } stroke)
        {
            return;
        }

        using var pen = new Pen(RenderTrackMapColor(stroke), Math.Max(1f, (float)primitive.StrokeWidth * Math.Min(scaleX, scaleY)))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        graphics.DrawLine(
            pen,
            ScalePoint(target, primitive.Points[0], scaleX, scaleY),
            ScalePoint(target, primitive.Points[1], scaleX, scaleY));
    }

    private static void DrawTrackMapMarker(
        Graphics graphics,
        RectangleF target,
        TrackMapRenderMarker marker,
        float scaleX,
        float scaleY,
        Func<float, FontStyle, Font> fontOf)
    {
        var center = ScalePoint(target, new TrackMapRenderPoint(marker.X, marker.Y), scaleX, scaleY);
        var radius = (float)marker.Radius * Math.Min(scaleX, scaleY);
        if (marker.AlertRingStroke is { } ringStroke && marker.AlertRingRadius > 0d)
        {
            var ringRadius = (float)marker.AlertRingRadius * Math.Min(scaleX, scaleY);
            var ringRect = new RectangleF(center.X - ringRadius, center.Y - ringRadius, ringRadius * 2f, ringRadius * 2f);
            using var ringPen = new Pen(
                RenderTrackMapColor(ringStroke),
                Math.Max(1f, (float)marker.AlertRingStrokeWidth * Math.Min(scaleX, scaleY)))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            graphics.DrawEllipse(ringPen, ringRect);
        }

        var markerRect = new RectangleF(center.X - radius, center.Y - radius, radius * 2f, radius * 2f);
        using (var brush = new SolidBrush(RenderTrackMapColor(marker.Fill)))
        {
            graphics.FillEllipse(brush, markerRect);
        }
        using (var pen = new Pen(RenderTrackMapColor(marker.Stroke), Math.Max(1f, (float)marker.StrokeWidth * Math.Min(scaleX, scaleY))))
        {
            graphics.DrawEllipse(pen, markerRect);
        }

        if (marker.Label is { Length: > 0 })
        {
            using var markerFont = fontOf((float)marker.LabelFontSize * Math.Min(scaleX, scaleY), FontStyle.Bold);
            DrawText(graphics, marker.Label, markerFont, RenderTrackMapColor(marker.LabelColor), markerRect, ContentAlignment.MiddleCenter);
        }
    }

    internal static void DrawPenaltyBadge(
        Graphics graphics,
        RectangleF target,
        TrackMapPenaltyBadge badge,
        float scaleX,
        float scaleY,
        Func<float, FontStyle, Font> fontOf)
    {
        var bounds = ScaleRect(target, badge.Bounds.X, badge.Bounds.Y, badge.Bounds.Width, badge.Bounds.Height, scaleX, scaleY);
        using var background = new SolidBrush(RenderTrackMapColor(badge.Fill));
        using var border = new Pen(Color.White);
        using var font = fontOf((float)badge.FontSize * Math.Min(scaleX, scaleY), FontStyle.Bold);
        graphics.FillEllipse(background, bounds);
        graphics.DrawEllipse(border, bounds);
        DrawText(graphics, badge.Penalty.Symbol, font, Color.White, bounds, ContentAlignment.MiddleCenter);
    }

    private static PointF ScalePoint(
        RectangleF target,
        TrackMapRenderPoint point,
        float scaleX,
        float scaleY)
    {
        return new PointF(
            target.Left + (float)point.X * scaleX,
            target.Top + (float)point.Y * scaleY);
    }

    private static Color RenderTrackMapColor(TrackMapRenderColor color)
    {
        return Color.FromArgb(
            Math.Clamp(color.Alpha, 0, 255),
            Math.Clamp(color.Red, 0, 255),
            Math.Clamp(color.Green, 0, 255),
            Math.Clamp(color.Blue, 0, 255));
    }

    private static RectangleF ScaleRect(
        RectangleF target, double x, double y, double width, double height, float scaleX, float scaleY)
    {
        return new RectangleF(
            target.Left + (float)x * scaleX,
            target.Top + (float)y * scaleY,
            (float)width * scaleX,
            (float)height * scaleY);
    }
}
