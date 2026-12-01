using System.Drawing.Imaging;
using Rhino.Display;

namespace LineCs.RhinoHost;

internal sealed record FramePixels(int Structure, int Enemies, int Allies, int TracerPixels, int BlackBackground,
    int HudText, int Overflow, int DrawBatches)
{
    public bool Passed => Structure >= 64 && BlackBackground >= 256 && DrawBatches > 0 && HudText >= 8 && Overflow == 0;

    public static FramePixels Capture(RhinoView view, string path, int batches, bool secondHudLine)
    {
        using var image = view.CaptureToBitmap(false, false, false)
            ?? throw new InvalidOperationException("Rhino viewport capture failed");
        image.Save(path, ImageFormat.Png);
        int structures = 0, enemies = 0, allies = 0, tracers = 0, black = 0, text = 0, overflow = 0;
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
                    if (Math.Abs(r - 180) < 24 && Math.Abs(g - 222) < 24 && b > 230)
                    {
                        if (y < hudEnd) text++; else overflow++;
                    }
                }
                else if (y > 70 && y < height - 52)
                {
                    if (r > 225 && g > 225 && b > 225) structures++;
                    if (r < 12 && g < 12 && b < 12) black++;
                    if (r > 220 && g is > 40 and < 100 && b is > 40 and < 105) enemies++;
                    if (r < 75 && g > 200 && b is > 76 and < 145) allies++;
                    if (r > 235 && g is > 180 and < 218 && b is > 47 and < 85) tracers++;
                }
            }
        }
        return new FramePixels(structures, enemies, allies, tracers, black, text, overflow, batches);
    }
}
