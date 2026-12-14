using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using TmrOverlay.App.Overlays.Flags;

namespace TmrOverlay.App.Overlays.SteamVr;

internal sealed class SteamVrFlagImage : IDisposable
{
    public const int Width = 384;
    public const int Height = 112;
    private readonly Bitmap _bitmap = new(Width, Height, PixelFormat.Format32bppArgb);
    private readonly Font _font = new("Segoe UI", 39f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly byte[] _rgba = new byte[Width * Height * 4];

    public byte[] Draw(FlagDisplayKind flag)
    {
        var (text, accent) = flag switch
        {
            FlagDisplayKind.Red => ("RED FLAG", Color.OrangeRed),
            FlagDisplayKind.Black => ("BLACK FLAG", Color.White),
            FlagDisplayKind.Meatball => ("REPAIR FLAG", Color.Orange),
            FlagDisplayKind.Yellow => ("YELLOW FLAG", Color.Gold),
            FlagDisplayKind.Caution => ("CAUTION", Color.Gold),
            FlagDisplayKind.Debris => ("DEBRIS", Color.Gold),
            FlagDisplayKind.Blue => ("BLUE FLAG", Color.DeepSkyBlue),
            FlagDisplayKind.White => ("WHITE FLAG", Color.White),
            FlagDisplayKind.Checkered => ("CHECKERED", Color.White),
            _ => throw new ArgumentOutOfRangeException(nameof(flag)),
        };

        using (var canvas = Graphics.FromImage(_bitmap))
        using (var band = new SolidBrush(accent))
        using (var alignment = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        })
        {
            canvas.Clear(Color.FromArgb(235, 17, 19, 25));
            canvas.FillRectangle(band, 0, 0, 12, Height);
            canvas.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            canvas.DrawString(text, _font, Brushes.White, new RectangleF(12, 0, Width - 12, Height), alignment);
        }

        var data = _bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, _rgba, y * Width * 4, Width * 4);
            }

            // The GDI bitmap's BGRA channels differ from OpenVR's RGBA image format.
            for (var pixel = 0; pixel < _rgba.Length; pixel += 4)
            {
                (_rgba[pixel], _rgba[pixel + 2]) = (_rgba[pixel + 2], _rgba[pixel]);
            }
        }
        finally
        {
            _bitmap.UnlockBits(data);
        }

        return _rgba;
    }

    public void Dispose()
    {
        _font.Dispose();
        _bitmap.Dispose();
    }
}
