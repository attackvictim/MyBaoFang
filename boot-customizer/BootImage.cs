using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace BootCustomizer;

enum FitMode { Fit, Fill, Stretch }

/// <summary>Turns any picture into the radio's 160x128 RGB565 (little-endian) boot logo.</summary>
static class BootImage
{
    public const int Width = 160, Height = 128;

    /// <summary>Loads a picture without keeping the file locked. Also reads raw .rgb565 logos.</summary>
    public static Bitmap Load(string path)
    {
        if (path.EndsWith(".rgb565", StringComparison.OrdinalIgnoreCase))
        {
            var raw = File.ReadAllBytes(path);
            if (raw.Length != Width * Height * 2)
                throw new InvalidDataException($"A .rgb565 logo must be {Width * Height * 2} bytes.");
            return FromRgb565(raw);
        }
        using var stream = new MemoryStream(File.ReadAllBytes(path));
        using var img = Image.FromStream(stream);
        return new Bitmap(img);
    }

    /// <summary>Places the picture on a black 160x128 screen; transparent parts become black.</summary>
    public static Bitmap Compose(Bitmap source, FitMode mode)
    {
        var screen = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(screen);
        g.Clear(Color.Black);
        if (source.Width == Width && source.Height == Height)
        {
            // Already screen-sized: copy it pixel for pixel.
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(source, new Rectangle(0, 0, Width, Height), 0, 0, Width, Height, GraphicsUnit.Pixel);
            return screen;
        }
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.HighQuality;

        float sx = (float)Width / source.Width, sy = (float)Height / source.Height;
        RectangleF dest = mode switch
        {
            FitMode.Stretch => new RectangleF(0, 0, Width, Height),
            _ => Centered(source.Width * (mode == FitMode.Fit ? Math.Min(sx, sy) : Math.Max(sx, sy)),
                          source.Height * (mode == FitMode.Fit ? Math.Min(sx, sy) : Math.Max(sx, sy))),
        };
        using var attrs = new ImageAttributes();
        attrs.SetWrapMode(WrapMode.TileFlipXY); // no grey fringe at the edges
        g.DrawImage(source, Rectangle.Round(dest), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attrs);
        return screen;
    }

    static RectangleF Centered(float w, float h) => new((Width - w) / 2, (Height - h) / 2, w, h);

    public static byte[] ToRgb565(Bitmap screen)
    {
        var raw = new byte[Width * Height * 2];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var c = screen.GetPixel(x, y);
                // Anything see-through ends up on black.
                int r = c.R * c.A / 255, g = c.G * c.A / 255, b = c.B * c.A / 255;
                int v = (r >> 3) << 11 | (g >> 2) << 5 | b >> 3;
                int i = (y * Width + x) * 2;
                raw[i] = (byte)v;
                raw[i + 1] = (byte)(v >> 8);
            }
        return raw;
    }

    /// <summary>What the radio will actually show (RGB565 colours), for the preview.</summary>
    public static Bitmap FromRgb565(byte[] raw)
    {
        var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int i = (y * Width + x) * 2;
                int v = raw[i] | raw[i + 1] << 8;
                int r = (v >> 11) & 31, g = (v >> 5) & 63, b = v & 31;
                bmp.SetPixel(x, y, Color.FromArgb(r * 255 / 31, g * 255 / 63, b * 255 / 31));
            }
        return bmp;
    }
}
