using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Rhino.Display;

namespace LineCs.RhinoHost;

internal sealed record FramePixels(int Structure, int TActors, int CtActors, int HudText, int Overflow, int DrawBatches)
{
    public bool Passed => Structure >= 64 && DrawBatches > 0 && HudText >= 8 && Overflow == 0;

    public static FramePixels Capture(RhinoView view, string path, int batches, bool secondHudLine)
    {
        using var image = view.CaptureToBitmap(false, false, false)
            ?? throw new InvalidOperationException("Rhino viewport capture failed");
        image.Save(path, ImageFormat.Png);
        int structures = 0, red = 0, blue = 0, text = 0, overflow = 0;
        int hudEnd = secondHudLine ? 62 : 36;
        var rectangle = new Rectangle(0, 0, image.Width, image.Height);
        var pixels = image.LockBits(rectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var scanline = new byte[image.Width * 4];
            for (int y = 0; y < image.Height; y++)
            {
                Marshal.Copy(pixels.Scan0 + y * pixels.Stride, scanline, 0, scanline.Length);
                for (int x = 0; x < image.Width; x++)
                {
                    var i = 4 * x;
                    int b = scanline[i], g = scanline[i + 1], r = scanline[i + 2];
                    if (y < hudEnd + 4 && x >= 12 && x < Math.Min(image.Width - 10, 550))
                    {
                        if (r > 205 && g > 205 && b > 205) { if (y < hudEnd) text++; else overflow++; }
                    }
                    else if (y > 70)
                    {
                        if (Math.Abs(r - 22) < 28 && Math.Abs(g - 166) < 28 && Math.Abs(b - 205) < 28) structures++;
                        if (r > 210 && g is > 35 and < 105 && b < 45) red++;
                        if (r < 65 && g is > 105 and < 178 && b > 220) blue++;
                    }
                }
            }
        }
        finally { image.UnlockBits(pixels); }
        return new FramePixels(structures, red, blue, text, overflow, batches);
    }
}
