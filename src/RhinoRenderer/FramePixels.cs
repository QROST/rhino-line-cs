using System.Drawing.Imaging;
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
        // Read the saved evidence with Eto, which supports whole-bitmap access on Mac.
        using var bitmap = new Eto.Drawing.Bitmap(path);
        using var pixels = bitmap.Lock();
        var width = bitmap.Width;
        var height = bitmap.Height;
        var hudRight = Math.Min(width - 10, 550);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var color = pixels.GetPixel(x, y);
                int r = color.Rb, g = color.Gb, b = color.Bb;
                if (y < hudEnd + 4 && x >= 12 && x < hudRight)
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
        return new FramePixels(structures, red, blue, text, overflow, batches);
    }
}
