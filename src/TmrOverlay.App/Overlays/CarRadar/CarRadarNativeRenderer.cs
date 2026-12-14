using System.Drawing;
using System.Drawing.Drawing2D;
using static TmrOverlay.App.Overlays.DesignV2.DesignV2RenderPrimitives;

namespace TmrOverlay.App.Overlays.CarRadar;

internal static class CarRadarNativeRenderer
{
    public static bool Draw(Graphics graphics, RectangleF rect, CarRadarRenderModel model, double alpha, string fontFamily)
    {
        var surfaceAlpha = Math.Clamp(alpha, 0d, 1d);
        if (!model.ShouldRender || surfaceAlpha <= model.MinimumVisibleAlpha)
        {
            return false;
        }

        var diameter = Math.Max(20, Math.Min(rect.Width, rect.Height));
        var radarRect = new RectangleF(
            rect.Left + (rect.Width - diameter) / 2f,
            rect.Top + (rect.Height - diameter) / 2f,
            diameter,
            diameter);
        var scaleX = radarRect.Width / (float)Math.Max(1d, model.Width);
        var scaleY = radarRect.Height / (float)Math.Max(1d, model.Height);

        DrawRenderCircle(graphics, radarRect, model.Background, scaleX, scaleY, surfaceAlpha);
        if (model.MulticlassArc is { } arc)
        {
            DrawRenderArc(graphics, radarRect, arc, scaleX, scaleY, surfaceAlpha);
        }

        foreach (var ring in model.Rings)
        {
            DrawRenderCircle(graphics, radarRect, ring, scaleX, scaleY, surfaceAlpha);
        }

        foreach (var car in model.Cars)
        {
            DrawRenderRectangle(graphics, radarRect, car, scaleX, scaleY, surfaceAlpha);
        }

        foreach (var label in model.Labels)
        {
            DrawRenderText(graphics, radarRect, label, scaleX, scaleY, surfaceAlpha, fontFamily);
        }
        return true;
    }

    private static void DrawRenderCircle(
        Graphics graphics,
        RectangleF target,
        CarRadarRenderCircle circle,
        float scaleX,
        float scaleY,
        double alphaMultiplier)
    {
        var rect = ScaleRect(target, circle.X, circle.Y, circle.Width, circle.Height, scaleX, scaleY);
        if (circle.Fill is { } fill)
        {
            using var brush = new SolidBrush(RenderColor(fill, alphaMultiplier));
            graphics.FillEllipse(brush, rect);
        }

        if (circle.Stroke is { } stroke && circle.StrokeWidth > 0d)
        {
            using var pen = new Pen(RenderColor(stroke, alphaMultiplier), Math.Max(1f, (float)circle.StrokeWidth * Math.Min(scaleX, scaleY)));
            graphics.DrawEllipse(pen, rect);
        }
    }

    private static void DrawRenderArc(
        Graphics graphics,
        RectangleF target,
        CarRadarRenderArc arc,
        float scaleX,
        float scaleY,
        double alphaMultiplier)
    {
        using var pen = new Pen(RenderColor(arc.Stroke, alphaMultiplier), Math.Max(1f, (float)arc.StrokeWidth * Math.Min(scaleX, scaleY)))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        graphics.DrawArc(
            pen,
            ScaleRect(target, arc.X, arc.Y, arc.Width, arc.Height, scaleX, scaleY),
            (float)arc.StartDegrees,
            (float)arc.SweepDegrees);
    }

    private static void DrawRenderRectangle(
        Graphics graphics,
        RectangleF target,
        CarRadarRenderRectangle rectangle,
        float scaleX,
        float scaleY,
        double alphaMultiplier)
    {
        var rect = ScaleRect(target, rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, scaleX, scaleY);
        using var path = RoundedPath(rect, (float)rectangle.Radius * Math.Min(scaleX, scaleY));
        using var brush = new SolidBrush(RenderColor(rectangle.Fill, alphaMultiplier));
        graphics.FillPath(brush, path);
        if (rectangle.StrokeWidth > 0d)
        {
            using var pen = new Pen(RenderColor(rectangle.Stroke, alphaMultiplier), Math.Max(1f, (float)rectangle.StrokeWidth * Math.Min(scaleX, scaleY)));
            graphics.DrawPath(pen, path);
        }
    }

    private static void DrawRenderText(
        Graphics graphics,
        RectangleF target,
        CarRadarRenderText label,
        float scaleX,
        float scaleY,
        double alphaMultiplier,
        string fontFamily)
    {
        using var font = CreateFont(fontFamily, (float)(label.FontSize * Math.Min(scaleX, scaleY)), label.Bold ? FontStyle.Bold : FontStyle.Regular);
        using var brush = new SolidBrush(RenderColor(label.Color, alphaMultiplier));
        using var format = new StringFormat
        {
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
            Alignment = label.Alignment switch
            {
                "center" => StringAlignment.Center,
                "far" => StringAlignment.Far,
                _ => StringAlignment.Near
            },
            LineAlignment = StringAlignment.Center
        };
        graphics.DrawString(
            label.Text,
            font,
            brush,
            ScaleRect(target, label.X, label.Y, label.Width, label.Height, scaleX, scaleY),
            format);
    }

    internal static RectangleF ScaleRect(
        RectangleF target,
        double x,
        double y,
        double width,
        double height,
        float scaleX,
        float scaleY)
    {
        return new RectangleF(
            target.Left + (float)x * scaleX,
            target.Top + (float)y * scaleY,
            (float)width * scaleX,
            (float)height * scaleY);
    }

    internal static Color RenderColor(CarRadarRenderColor color, double alphaMultiplier = 1d)
    {
        return Color.FromArgb(
            (int)Math.Round(Math.Clamp(color.Alpha * alphaMultiplier, 0d, 255d)),
            Math.Clamp(color.Red, 0, 255),
            Math.Clamp(color.Green, 0, 255),
            Math.Clamp(color.Blue, 0, 255));
    }
}
