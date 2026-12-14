using System.Drawing;
using System.Drawing.Drawing2D;
using TmrOverlay.App.Overlays.SimpleTelemetry;

namespace TmrOverlay.App.Overlays.DesignV2;

internal static class DesignV2RenderPrimitives
{
    internal static DesignV2LayoutRect LayoutRect(Rectangle bounds)
    {
        return new DesignV2LayoutRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    internal static DesignV2LayoutRect LayoutRect(RectangleF bounds)
    {
        return new DesignV2LayoutRect(
            RoundLayout(bounds.X),
            RoundLayout(bounds.Y),
            RoundLayout(bounds.Width),
            RoundLayout(bounds.Height));
    }

    internal static DesignV2LayoutRect? LayoutRect(RectangleF? bounds)
    {
        return bounds is { } value ? LayoutRect(value) : null;
    }

    internal static DesignV2LayoutPoint LayoutPoint(PointF point)
    {
        return LayoutPoint(point.X, point.Y);
    }

    internal static DesignV2LayoutPoint LayoutPoint(float x, float y)
    {
        return new DesignV2LayoutPoint(RoundLayout(x), RoundLayout(y));
    }

    internal static float RoundLayout(float value)
    {
        return MathF.Round(value, 3);
    }

    internal static string ColorHex(Color color)
    {
        return $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    internal static DesignV2Evidence EvidenceFor(SimpleTelemetryTone tone)
    {
        return tone switch
        {
            SimpleTelemetryTone.Success => DesignV2Evidence.Live,
            SimpleTelemetryTone.Info => DesignV2Evidence.Measured,
            SimpleTelemetryTone.Modeled => DesignV2Evidence.Modeled,
            SimpleTelemetryTone.Warning => DesignV2Evidence.Partial,
            SimpleTelemetryTone.Error => DesignV2Evidence.Error,
            SimpleTelemetryTone.Waiting => DesignV2Evidence.Unavailable,
            SimpleTelemetryTone.Normal => DesignV2Evidence.Neutral,
            _ => DesignV2Evidence.Live
        };
    }

    internal static void DrawText(Graphics graphics, string text, Font font, Color color, RectangleF bounds, ContentAlignment alignment = ContentAlignment.MiddleLeft)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
            Alignment = alignment switch
            {
                ContentAlignment.MiddleCenter => StringAlignment.Center,
                ContentAlignment.MiddleRight => StringAlignment.Far,
                _ => StringAlignment.Near
            },
            LineAlignment = StringAlignment.Center
        };
        graphics.DrawString(text, font, brush, bounds, format);
    }

    internal static void FillRounded(Graphics graphics, RectangleF rect, float radius, Color fill, Color? stroke)
    {
        using var path = RoundedPath(rect, radius);
        using var brush = new SolidBrush(fill);
        graphics.FillPath(brush, path);
        if (stroke is { } strokeColor)
        {
            using var pen = new Pen(strokeColor, 1f);
            graphics.DrawPath(pen, path);
        }
    }

    internal static GraphicsPath RoundedPath(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Max(0, radius * 2);
        if (diameter <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }

        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static Font CreateFont(string fontFamily, float size, FontStyle style = FontStyle.Regular)
    {
        return new Font(string.IsNullOrWhiteSpace(fontFamily) ? "Segoe UI" : fontFamily, size, style, GraphicsUnit.Point);
    }
}
