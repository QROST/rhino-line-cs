using System.Collections.Immutable;
using System.Diagnostics;
using System.Drawing;
using Vector3 = System.Numerics.Vector3;
using LineCs.Contracts;
using Rhino.Display;
using Rhino.Geometry;
using Point = System.Drawing.Point;
using Edge = LineCs.Contracts.Edge;

namespace LineCs.RhinoHost;

// Lifetime and all Rhino calls belong to the UI thread. Only Publish crosses threads.
internal sealed class WorldConduit : DisplayConduit, IDisposable
{
    internal static readonly Color Structure = Color.White;
    internal static readonly Color Ally = Color.FromArgb(48, 230, 110);
    internal static readonly Color Enemy = Color.FromArgb(255, 68, 72);
    internal static readonly Color Tracer = Color.FromArgb(255, 199, 65);
    internal static readonly Color Reticle = Color.FromArgb(90, 206, 232);
    internal static readonly Color HudText = Color.FromArgb(180, 222, 255);
    internal static readonly Color HpFill = Color.FromArgb(54, 200, 184);
    internal static readonly Color HeadHit = Color.FromArgb(255, 135, 50);
    private static readonly Color BarTrack = Color.FromArgb(72, 80, 89);
    private readonly uint document;
    private readonly Guid viewport;
    private readonly ICollision? collision;
    private readonly (BoundingBox Bounds, Line[] Lines)[] edges;
    private readonly (BoundingBox Bounds, Mesh Surface)[] surfaces;
    private readonly BoundingBox bounds;
    private readonly DisplayMaterial depth = new(Color.Gray);
    private readonly Mesh actorBody = new();
    private readonly List<Line> actorLines = new();
    private readonly Line[] pickupLines;
    private readonly Line[] siteA = [new(-14,-12,3, 0,16,3), new(0,16,3,14,-12,3), new(-8,0,3,8,0,3)];
    private readonly Line[] siteB = [new(-10,-14,3,-10,15,3), new(-10,15,3,4,15,3), new(4,15,3,11,8,3),
        new(11,8,3,4,1,3), new(4,1,3,-10,1,3), new(4,1,3,12,-6,3), new(12,-6,3,4,-14,3), new(4,-14,3,-10,-14,3)];
    private readonly Line[] objective = new BoundingBox(-6,-6,0,6,6,9).GetEdges();
    private sealed record Presentation(RenderSnapshot Frame, int CameraActorId, string Status,
        HitRegion Hit, bool Hurt);
    private Presentation? latest;
    private Presentation? current;
    private RenderSnapshot? drawing;
    internal long ScenePasses { get; private set; }
    internal long HudPasses { get; private set; }
    internal BoundingBox MapBounds => bounds;
    internal long GeometryCpuTicks { get; private set; }
    internal long HudCpuTicks { get; private set; }
    internal long MaxGeometryCpuTicks { get; private set; }
    internal int LastVisibleLineBatches { get; private set; }

    public WorldConduit(uint document, Guid viewport, ImmutableArray<Edge> lines,
        ImmutableArray<Triangle> triangles, ICollision? collision = null)
    {
        this.document = document;
        this.viewport = viewport;
        this.collision = collision;
        edges = lines.GroupBy(e => Cell((e.A + e.B) / 2))
            .Select(g => g.Select(e => new Line(ToPoint(e.A), ToPoint(e.B))).ToArray())
            .Select(batch => (new BoundingBox(batch.SelectMany(l => new[] { l.From, l.To })), batch)).ToArray();
        surfaces = triangles.GroupBy(t => Cell((t.A + t.B + t.C) / 3))
            .Select(g =>
            {
                var mesh = new Mesh();
                foreach (var t in g)
                {
                    var i = mesh.Vertices.Count;
                    mesh.Vertices.Add(ToPoint(t.A)); mesh.Vertices.Add(ToPoint(t.B)); mesh.Vertices.Add(ToPoint(t.C));
                    mesh.Faces.AddFace(i, i + 1, i + 2);
                }
                mesh.Normals.ComputeNormals();
                mesh.Compact();
                return (mesh.GetBoundingBox(true), mesh);
            }).ToArray();
        var world = BoundingBox.Empty;
        foreach (var group in edges) world.Union(group.Bounds);
        foreach (var group in surfaces) world.Union(group.Bounds);
        world.Inflate(80); // Actors and pickups can extend above a flat map.
        bounds = world;

        // One local model shared by all avatars, +X faces forward.
        AddBodyBox(-7, -10, -6, 7, 10, 17);
        AddBodyBox(-5, -6, 18, 8, 6, 31);
        AddBodyBox(-5, -9, -34, 4, -2, -6);
        AddBodyBox(-5, 2, -34, 4, 9, -6);
        AddBodyBox(-4, -14, 0, 10, -10, 15);
        AddBodyBox(-4, 10, 0, 10, 14, 15);
        actorBody.Normals.ComputeNormals(); actorBody.Compact();
        pickupLines = new BoundingBox(-8, -3, 0, 8, 3, 4).GetEdges();
    }

    private static (int, int, int) Cell(Vector3 p) =>
        ((int)MathF.Floor(p.X / 512), (int)MathF.Floor(p.Y / 512), (int)MathF.Floor(p.Z / 256));
    internal static Point3d ToPoint(Vector3 p) => new(p.X, p.Y, p.Z);

    private void AddBodyBox(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        var box = new BoundingBox(x0, y0, z0, x1, y1, z1);
        using var mesh = Mesh.CreateFromBox(box, 1, 1, 1);
        actorBody.Append(mesh);
        actorLines.AddRange(box.GetEdges());
    }

    public void Publish(RenderSnapshot frame, int? cameraActorId = null, string status = "",
        HitRegion hit = HitRegion.None, bool hurt = false) =>
        Volatile.Write(ref latest, new Presentation(frame, cameraActorId ?? frame.LocalActorId, status, hit, hurt));
    private bool Matches(DrawEventArgs e) => e.RhinoDoc?.RuntimeSerialNumber == document && e.Viewport.Id == viewport;

    protected override void CalculateBoundingBox(CalculateBoundingBoxEventArgs e)
    {
        if (Matches(e)) e.IncludeBoundingBox(bounds);
    }

    protected override void PostDrawObjects(DrawEventArgs e)
    {
        if (!Matches(e)) return;
        var begin = Stopwatch.GetTimestamp();
        current = Volatile.Read(ref latest);
        drawing = current?.Frame;
        var d = e.Display;
        // Isolated to this document and viewport. Rhino paints its original background
        // again on the first redraw after the conduit is disabled.
        d.ClearFrameBuffer(Color.Black);
        d.PushDepthTesting(true);
        try
        {
            d.PushDepthWriting(true);
            try
            {
                d.EnableColorWriting(false);
                try
                {
                    foreach (var group in surfaces)
                        if (d.IsVisible(group.Bounds)) d.DrawMeshShaded(group.Surface, depth);
                    DrawActors(d, true);
                }
                finally { d.EnableColorWriting(true); }
            }
            finally { d.PopDepthWriting(); }
            d.PushDepthWriting(false);
            var oldBias = d.ZBiasMode;
            try
            {
                // Depth edges lie on the mesh surface. Rhino's native polygon bias
                // separates coplanar wires while retaining depth testing against walls.
                d.ZBiasMode = ZBiasMode.TowardsCamera;
                LastVisibleLineBatches = 0;
                foreach (var group in edges)
                    if (d.IsVisible(group.Bounds))
                    {
                        d.DrawLines(group.Lines, Structure, 2);
                        LastVisibleLineBatches++;
                    }
                DrawActors(d, false);
                if (drawing is { } shots) DrawShots(d, shots);
                if (drawing is { } frame)
                    foreach (var item in frame.Items)
                    {
                        d.PushModelTransform(Transform.Translation(item.Center.X, item.Center.Y, item.Center.Z));
                        try
                        {
                            var (model, color) = item.Kind switch
                            {
                                "site-A" => (siteA, Color.Magenta),
                                "site-B" => (siteB, Color.LimeGreen),
                                _ when item.Kind.StartsWith("c4-", StringComparison.Ordinal) => (objective, Color.Red),
                                _ => (pickupLines, Color.Goldenrod)
                            };
                            d.DrawLines(model, color, 2);
                        }
                        finally { d.PopModelTransform(); }
                    }
            }
            finally { d.ZBiasMode = oldBias; d.PopDepthWriting(); }
        }
        finally { d.PopDepthTesting(); }
        long elapsed = Stopwatch.GetTimestamp() - begin;
        GeometryCpuTicks += elapsed;
        MaxGeometryCpuTicks = Math.Max(MaxGeometryCpuTicks, elapsed);
        ScenePasses++;
    }

    private void DrawActors(DisplayPipeline d, bool depthOnly)
    {
        if (drawing is not { } frame) return;
        var localTeam = frame.Actors.FirstOrDefault(a => a.Id == frame.LocalActorId).Team;
        foreach (var actor in frame.Actors)
        {
            if (actor.Id == current?.CameraActorId || actor.Health <= 0) continue;
            var move = Transform.Translation(actor.Center.X, actor.Center.Y, actor.Center.Z);
            var rotate = Transform.Rotation(actor.Yaw, Vector3d.ZAxis, Point3d.Origin);
            var pose = Transform.Scale(Plane.WorldXY, 1, 1, actor.Posture == Stance.Crouch ? .5 : 1);
            d.PushModelTransform(move * rotate * pose);
            try
            {
                if (depthOnly) d.DrawMeshShaded(actorBody, depth);
                else d.DrawLines(actorLines, actor.Team == localTeam ? Ally : Enemy, 2);
            }
            finally { d.PopModelTransform(); }
            if (!depthOnly && CanSeeHealth(d, actor))
            {
                var anchor = ToPoint(actor.Center) + Vector3d.ZAxis * (actor.Posture == Stance.Stand ? 39 : 22);
                var left = anchor - d.Viewport.CameraX * 12;
                var span = d.Viewport.CameraX * 24;
                d.DrawLine(left, left + span, BarTrack, 4);
                d.DrawLine(left, left + span * Math.Clamp(actor.Health / 100.0, 0, 1),
                    actor.Team == localTeam ? Ally : Enemy, 3);
            }
        }
    }

    private bool CanSeeHealth(DisplayPipeline display, ActorView actor)
    {
        if (collision == null) return true;
        var eye = display.Viewport.CameraLocation;
        var start = new Vector3((float)eye.X, (float)eye.Y, (float)eye.Z);
        var head = actor.Center + Vector3.UnitZ * (actor.Posture == Stance.Stand ? 24 : 12);
        var trace = collision.TraceRay(start, head);
        return !trace.StartSolid && !trace.AllSolid && trace.Fraction >= 1;
    }

    private void DrawShots(DisplayPipeline d, RenderSnapshot frame)
    {
        foreach (var shot in frame.RecentShots)
        {
            var start = ToPoint(shot.Start);
            var end = ToPoint(shot.End);
            var direction = end - start;
            if (direction.Length < .001) continue;
            if (shot.ShooterId == current?.CameraActorId)
            {
                // A line starting at the viewer's eye projects to a single pixel.
                // Offset its visual origin only. The endpoint remains the simulated impact.
                var scale = Math.Min(1, direction.Length / 36);
                direction.Unitize();
                start += (direction * 14 + d.Viewport.CameraX * 5 - d.Viewport.CameraY * 4) * scale;
            }
            d.DrawLine(start, end, Tracer, 2);
        }
    }

    protected override void DrawForeground(DrawEventArgs e)
    {
        if (!Matches(e) || drawing is not { } frame) return;
        var begin = Stopwatch.GetTimestamp();
        var width = e.Viewport.Size.Width;
        var height = e.Viewport.Size.Height;
        var x = width / 2;
        var y = height / 2;
        e.Display.Draw2dLine(new Point(x - 6, y), new Point(x + 6, y), Reticle, 2);
        e.Display.Draw2dLine(new Point(x, y - 6), new Point(x, y + 6), Reticle, 2);
        if (current is { Hit: not HitRegion.None } feedback)
        {
            var color = feedback.Hit == HitRegion.Head ? HeadHit : Color.White;
            for (int dx = -1; dx <= 1; dx += 2)
                for (int dy = -1; dy <= 1; dy += 2)
                    e.Display.Draw2dLine(new Point(x + dx * 6, y + dy * 6),
                        new Point(x + dx * 13, y + dy * 13), color, 2);
            e.Display.Draw2dText(feedback.Hit == HitRegion.Head ? "HEADSHOT" : "HIT",
                color, new Point2d(x + 17, y + 9), false, 14);
        }
        var player = frame.Actors.FirstOrDefault(a => a.Id == frame.LocalActorId);
        string label = current?.Status is { Length: > 0 } status
            ? $"R{frame.Round}  |  {status}"
            : $"Round {frame.Round}  {frame.Phase}  Ammo {frame.Ammo}";
        e.Display.Draw2dRectangle(new Rectangle(8, 6, Math.Max(1, Math.Min(680, width - 16)), 30), Color.Black, 0, Color.FromArgb(32, 32, 36));
        e.Display.Draw2dText(label, HudText, new Point2d(15, 12), false, 16);
        var hpWidth = Math.Clamp(width - 30, 1, 150);
        var hpY = Math.Max(0, height - 23);
        var hp = Math.Clamp(player.Health, 0, 100);
        e.Display.Draw2dText($"HP {hp}", Color.White, new Point2d(14, hpY - 21), false, 15);
        e.Display.Draw2dRectangle(new Rectangle(14, hpY, hpWidth, 9), BarTrack, 0, BarTrack);
        if (hp > 0)
        {
            var fill = current?.Hurt == true ? Enemy : HpFill;
            e.Display.Draw2dRectangle(new Rectangle(14, hpY, Math.Max(1, hp * hpWidth / 100), 9), fill, 0, fill);
        }
        if (frame.ObjectiveHud.Length > 0)
        {
            e.Display.Draw2dRectangle(new Rectangle(8, 36, Math.Min(720, width - 16), 26), Color.Black, 0, Color.FromArgb(32, 32, 36));
            e.Display.Draw2dText(frame.ObjectiveHud, Color.Gold, new Point2d(15, 40), false, 15);
        }
        HudCpuTicks += Stopwatch.GetTimestamp() - begin;
        HudPasses++;
    }

    public void Dispose()
    {
        Enabled = false;
        foreach (var group in surfaces) group.Surface.Dispose();
        actorBody.Dispose();
        depth.Dispose();
    }
}
