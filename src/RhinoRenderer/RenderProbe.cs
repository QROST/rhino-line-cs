using System.Collections.Immutable;
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using LineCs.Contracts;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace LineCs.RhinoHost;

internal static class RenderProbe
{
    public static object Measure(RhinoDoc doc, string request)
    {
        var view = doc.Views.ActiveView ?? throw new InvalidOperationException("No active view");
        var vp = view.ActiveViewport;
        using var previous = new ViewportInfo(vp);
        var target = vp.CameraTarget;
        Vector3 A = new(-35, -50, 20), B = new(35, -50, 20), C = new(35, 50, 20), D = new(-35, 50, 20);
        ImmutableArray<LineCs.Contracts.Edge> lines = [
            new(new(-100, -18, 0), new(100, -18, 0)),
            new(new(-100, 18, 40), new(100, 18, 40))];
        using var conduit = new WorldConduit(doc.RuntimeSerialNumber, vp.Id, lines, [new(A, B, C), new(A, C, D)]);
        conduit.Publish(new RenderSnapshot(1, 1, "Occlusion fixture", [], [], 0, 0, 0, ""));
        try
        {
            vp.SetToPlanView(Point3d.Origin, Vector3d.XAxis, Vector3d.YAxis, false);
            vp.ZoomBoundingBox(new BoundingBox(-122, -80, -10, 122, 80, 50));
            conduit.Enabled = true;
            view.Redraw();
            using var bitmap = view.CaptureToBitmap(false, false, false)
                ?? throw new InvalidOperationException("Rhino CaptureToBitmap returned null");
            bitmap.Save(Path.Combine(request, "render.png"), ImageFormat.Png);
            int Hits(double x, double y, double z, Func<Color, bool> matches)
            {
                var uv = vp.WorldToClient(new Point3d(x, y, z));
                var px = (int)Math.Round(uv.X * bitmap.Width / vp.Size.Width);
                var py = (int)Math.Round(uv.Y * bitmap.Height / vp.Size.Height);
                var hits = 0;
                for (int i = Math.Max(0, px - 5); i <= Math.Min(bitmap.Width - 1, px + 5); i++)
                    for (int j = Math.Max(0, py - 5); j <= Math.Min(bitmap.Height - 1, py + 5); j++)
                        if (matches(bitmap.GetPixel(i, j))) hits++;
                return hits;
            }
            bool IsStructure(Color c) => c.B - c.R > 68 && c.G - c.R > 48;
            var exposed = Hits(-70, -18, 0, IsStructure);
            var behind = Hits(0, -18, 0, IsStructure);
            var inFront = Hits(0, 18, 40, IsStructure);
            var center = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
            bool crosshair = center.G - center.R > 65 && center.G - center.B > 55;
            return new { passed = exposed >= 3 && behind == 0 && inFront >= 3 && crosshair &&
                                  conduit.ScenePasses > 0 && conduit.HudPasses > 0,
                exposed, behind, inFront, crosshair, centerPixel = center.ToArgb(),
                scenePasses = conduit.ScenePasses, hudPasses = conduit.HudPasses,
                width = bitmap.Width, height = bitmap.Height, viewportWidth = vp.Size.Width,
                viewportHeight = vp.Size.Height, fixture = "synthetic-orthographic-occlusion-v1" };
        }
        catch (Exception ex)
        {
            return new { passed = false, error = ex.GetType().Name + ": " + ex.Message,
                scenePasses = conduit.ScenePasses, hudPasses = conduit.HudPasses };
        }
        finally
        {
            conduit.Enabled = false;
            vp.SetViewProjection(previous, false);
            vp.SetCameraTarget(target, false);
            view.Redraw();
        }
    }
}
