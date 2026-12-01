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
        ImmutableArray<ActorView> actors = [
            new(0, Team.T, Vector3.Zero, 0, Stance.Stand, 50),
            new(1, Team.T, new(-72, 38, 0), 0, Stance.Stand, 100),
            new(2, Team.CT, new(72, 38, 0), 0, Stance.Stand, 50)];
        conduit.Publish(new RenderSnapshot(1, 1, "live", actors, [], 0, 0, 5, "")
        {
            RecentShots = [new(1, 1, new(-100, -38, 0), new(100, -38, 0), -1, HitRegion.None, 0)]
        }, hit: HitRegion.Head);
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
            bool IsStructure(Color c) => c.R > 225 && c.G > 225 && c.B > 225;
            bool Near(Color a, Color b) => Math.Abs(a.R - b.R) < 28 &&
                Math.Abs(a.G - b.G) < 28 && Math.Abs(a.B - b.B) < 28;
            var exposed = Hits(-70, -18, 0, IsStructure);
            var behind = Hits(0, -18, 0, IsStructure);
            var inFront = Hits(0, 18, 40, IsStructure);
            var center = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
            bool crosshair = Near(center, WorldConduit.Reticle);
            bool background = Hits(-72, -55, 0, c => Near(c, Color.Black)) >= 50;
            int ally = Hits(-65, 43, 0, c => Near(c, WorldConduit.Ally));
            int enemy = Hits(79, 43, 0, c => Near(c, WorldConduit.Enemy));
            int tracer = Hits(-70, -38, 0, c => Near(c, WorldConduit.Tracer));
            int occludedTracer = Hits(0, -38, 0, c => Near(c, WorldConduit.Tracer));
            Color HudPixel(int x, int y) => bitmap.GetPixel(
                x * bitmap.Width / vp.Size.Width, y * bitmap.Height / vp.Size.Height);
            bool halfHealth = Near(HudPixel(28, vp.Size.Height - 19), WorldConduit.HpFill) &&
                !Near(HudPixel(140, vp.Size.Height - 19), WorldConduit.HpFill);
            bool hitMarker = Near(HudPixel(vp.Size.Width / 2 + 9, vp.Size.Height / 2 + 9), WorldConduit.HeadHit);
            return new { passed = exposed >= 3 && behind == 0 && inFront >= 3 && crosshair && background &&
                                  ally > 0 && enemy > 0 && tracer > 0 && occludedTracer == 0 && halfHealth &&
                                  hitMarker && conduit.ScenePasses > 0 && conduit.HudPasses > 0,
                exposed, behind, inFront, crosshair, background, ally, enemy, tracer, occludedTracer,
                halfHealth, hitMarker, centerPixel = center.ToArgb(),
                scenePasses = conduit.ScenePasses, hudPasses = conduit.HudPasses,
                width = bitmap.Width, height = bitmap.Height, viewportWidth = vp.Size.Width,
                viewportHeight = vp.Size.Height, fixture = "synthetic-combat-feedback-orthographic-v2" };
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
