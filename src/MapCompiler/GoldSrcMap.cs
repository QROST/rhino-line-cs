using LineCs.Contracts;
using System.Collections.Immutable;
using System.Numerics;
using System.Security.Cryptography;

namespace LineCs.MapCompiler;

public sealed class GoldSrcMap
{
    public SceneGeometry Geometry { get; }
    public ImmutableArray<MapEntity> Entities { get; }
    public ImmutableArray<MapEntity> TriggerVolumes { get; }
    public ImmutableArray<MapEntity> DeferredBrushModels { get; }
    public ImmutableArray<MapEntity> VisualOnlyBrushes { get; }
    public ImmutableArray<MapEntity> RoundEndBreakables { get; }
    private readonly BspCollision collision;

    private GoldSrcMap(SceneGeometry geometry, BspCollision collision, ImmutableArray<MapEntity> entities,
        ImmutableArray<MapEntity> triggers, ImmutableArray<MapEntity> deferred,
        ImmutableArray<MapEntity> visualOnly, ImmutableArray<MapEntity> roundEndBreakables)
    {
        Geometry = geometry;
        this.collision = collision;
        Entities = entities;
        TriggerVolumes = triggers;
        DeferredBrushModels = deferred;
        VisualOnlyBrushes = visualOnly;
        RoundEndBreakables = roundEndBreakables;
    }

    public bool InsideTrigger(int index, Vector3 point)
    {
        MapEntity trigger = TriggerVolumes[index];
        return collision.Contains(new Brush(trigger.Model!.Value, trigger.Origin), point);
    }

    public static GoldSrcMap Load(string path, string source, string version, string? expectedSha256 = null)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length is < 124 or > BspReader.MaxBytes) throw new InvalidDataException("Unsupported BSP size.");
        byte[] bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        return Compile(bytes, Path.GetFileNameWithoutExtension(path), source, version, expectedSha256);
    }

    public static GoldSrcMap Compile(byte[] bytes, string name, string source, string version, string? expectedSha256 = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        var reader = new BspReader(bytes);
        string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (expectedSha256 != null && !hash.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Map SHA-256 differs from the selected variant.");
        var identity = new MapIdentity(name, source, version, bytes.Length, hash);
        var models = reader.Models();
        if (models.Length == 0) throw new InvalidDataException("Missing world model.");
        var entities = MapEntities.Parse(reader.EntityBytes(), models.Length);
        var solids = new List<Brush> { new(0, Vector3.Zero) };
        var triggers = ImmutableArray.CreateBuilder<MapEntity>();
        var deferred = ImmutableArray.CreateBuilder<MapEntity>();
        var visualOnly = ImmutableArray.CreateBuilder<MapEntity>();
        var breakables = ImmutableArray.CreateBuilder<MapEntity>();
        // Only bomb-site completion targets qualify as solid, round-long scenery.
        var roundEndTargets = entities.Where(e => e.ClassName == "func_bomb_target")
            .Select(e => e.Properties.GetValueOrDefault("target", "")).Where(s => s.Length > 0).ToHashSet();
        roundEndTargets.ExceptWith(entities.Where(e => e.ClassName != "func_bomb_target")
            .Select(e => e.Properties.GetValueOrDefault("target", "")));
        foreach (var entity in entities.Where(e => e.Model.HasValue))
        {
            if (HasRotation(entity)) { deferred.Add(entity); continue; }
            if (IsTrigger(entity.ClassName)) triggers.Add(entity);
            else if (entity.ClassName == "func_illusionary") visualOnly.Add(entity);
            else if (entity.ClassName == "func_wall")
                solids.Add(new Brush(entity.Model!.Value, entity.Origin));
            else if (entity.ClassName == "func_breakable" && roundEndTargets.Contains(
                entity.Properties.GetValueOrDefault("targetname", "")) && int.TryParse(
                entity.Properties.GetValueOrDefault("spawnflags", ""), out int flags) && (flags & 1) != 0)
            {
                solids.Add(new Brush(entity.Model!.Value, entity.Origin));
                breakables.Add(entity);
            }
            else deferred.Add(entity);
        }
        Plane[] planes = reader.Planes();
        var collision = new BspCollision(reader, models, planes, solids.ToArray(), hash);
        var edges = new List<Edge>();
        var triangles = new List<Triangle>();
        var floors = new List<Vector3>();
        var decorations = visualOnly.Select(e => new Brush(e.Model!.Value,e.Origin)).ToArray();
        ExtractGeometry(reader, models, planes, solids, decorations, edges, triangles, floors);
        var geometry = new SceneGeometry(identity, edges.ToImmutableArray(), triangles.ToImmutableArray(),
            collision, MakeNavigation(floors, collision));
        return new GoldSrcMap(geometry, collision, entities, triggers.ToImmutable(), deferred.ToImmutable(),
            visualOnly.ToImmutable(), breakables.ToImmutable());
    }

    private static bool IsTrigger(string name) => name.StartsWith("trigger_", StringComparison.Ordinal)
        || name is "func_bomb_target" or "func_buyzone" or "func_hostage_rescue"
        or "func_escapezone" or "func_vip_safetyzone" or "func_ladder";

    private static bool HasRotation(MapEntity e) =>
        e.Properties.TryGetValue("angles", out string? a) && a != "0 0 0" ||
        e.Properties.TryGetValue("angle", out string? yaw) && yaw != "0";

    private static void ExtractGeometry(BspReader reader, Model[] models, Plane[] planes, List<Brush> solids, Brush[] decorations,
        List<Edge> edges, List<Triangle> triangles, List<Vector3> floors)
    {
        Vector3[] vertices = reader.Vertices();
        Face[] faces = reader.Faces();
        Segment[] segments = reader.Edges();
        int[] surf = reader.SurfEdges();
        foreach (var model in models) BspReader.CheckRange(model.FirstFace, model.Faces, faces.Length, "model faces");
        var adjacency = new Dictionary<Edge, (Vector3 Normal, bool Forward, bool Seam, bool Crease)>();
        foreach (var brush in solids.Concat(decorations))
        {
            Model model = models[brush.Model];
            for (int f = model.FirstFace; f < model.FirstFace + model.Faces; f++)
            {
                Face face = faces[f];
                BspReader.CheckRange(face.Start, face.Count, surf.Length, "face surfedges");
                Vector3 normal = planes[BspReader.Index(face.Plane, planes.Length, "face plane")].Normal;
                if (face.Count < 3 || face.Side is < 0 or > 1) throw new InvalidDataException("Invalid polygon.");
                if (face.Side == 1) normal = -normal;
                var loop = new Vector3[face.Count];
                int first = -1, prev = -1;
                for (int i = 0; i < loop.Length; i++)
                {
                    int signed = surf[face.Start + i];
                    if (signed == 0 || signed == int.MinValue) throw new InvalidDataException("Invalid signed surfedge.");
                    Segment e = segments[BspReader.Index(Math.Abs(signed), segments.Length, "edge")];
                    int a = signed > 0 ? e.First : e.Last, b = signed > 0 ? e.Last : e.First;
                    if (i == 0) first = a;
                    else if (a != prev) throw new InvalidDataException("Disconnected polygon boundary.");
                    prev = b;
                    loop[i] = vertices[BspReader.Index(a, vertices.Length, "vertex")] + brush.Origin;
                }
                if (prev != first) throw new InvalidDataException("Open BSP polygon.");
                Vector3 sum = Vector3.Zero;
                for (int i = 0; i < loop.Length; i++)
                {
                    Vector3 a = loop[i], b = loop[(i+1) % loop.Length];
                    var edge = Compare(a, b) < 0 ? new Edge(a, b) : new Edge(b, a);
                    if (a != b)
                    {
                        bool forward = a == edge.A;
                        if (adjacency.TryGetValue(edge, out var other))
                        {
                            bool coplanar = Vector3.Dot(normal, other.Normal) > .99999f;
                            adjacency[edge] = (other.Normal, other.Forward,
                                other.Seam || (coplanar && forward != other.Forward), other.Crease || !coplanar);
                        }
                        else adjacency.Add(edge, (normal, forward, false, false));
                    }
                    sum += a;
                    if (i < 1 || i + 1 == loop.Length) continue;
                    float winding = Vector3.Dot(Vector3.Cross(a - loop[0], b - loop[0]), normal);
                    if (winding == 0) continue;
                    triangles.Add(winding > 0 ? new Triangle(loop[0], a, b) : new Triangle(loop[0], b, a));
                }
                if (normal.Z >= CharacterShapeProfile.GoldSrc.WalkableNormalZ && solids.Contains(brush))
                    floors.Add(sum / loop.Length);
            }
        }
        foreach (var (edge, facesAtEdge) in adjacency)
            if (!facesAtEdge.Seam || facesAtEdge.Crease) edges.Add(edge);
    }

    private static int Compare(Vector3 a, Vector3 b)
    {
        int value = a.X.CompareTo(b.X);
        if (value == 0) value = a.Y.CompareTo(b.Y);
        return value != 0 ? value : a.Z.CompareTo(b.Z);
    }

    private static NavGraph MakeNavigation(List<Vector3> floors, ICollision collision)
    {
        var nodes = ImmutableArray.CreateBuilder<NavNode>();
        var links = ImmutableArray.CreateBuilder<NavLink>();
        const float reach = 256;
        var cells = new Dictionary<(int, int, int), List<NavNode>>();
        var positions = new HashSet<Vector3>();
        foreach (Vector3 floor in floors)
        {
            Vector3 center = floor + Vector3.UnitZ * (CharacterShapeProfile.GoldSrc.StandHalfHeight + .125f);
            if (!positions.Add(center) || collision.TraceHull(center, center, Stance.Stand).StartSolid) continue;
            var cell = ((int)MathF.Floor(center.X/reach), (int)MathF.Floor(center.Y/reach), (int)MathF.Floor(center.Z/reach));
            var node = new NavNode(nodes.Count, center);
            var neighbors = new List<(NavNode Node, float Distance)>();
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
            for (int z = -1; z <= 1; z++)
            {
                if (!cells.TryGetValue((cell.Item1+x, cell.Item2+y, cell.Item3+z), out var bucket)) continue;
                foreach (var other in bucket)
                {
                    float d = Vector3.DistanceSquared(other.Center, center);
                    if (d <= reach*reach) neighbors.Add((other, d));
                }
            }
            foreach (var (other, _) in neighbors.OrderBy(n => n.Distance).ThenBy(n => n.Node.Id).Take(8))
            {
                Trace tr = collision.TraceHull(center, other.Center, Stance.Stand);
                if (tr.StartSolid || tr.Fraction < 1) continue;
                links.Add(new NavLink(node.Id, other.Id, Stance.Stand, false));
                links.Add(new NavLink(other.Id, node.Id, Stance.Stand, false));
            }
            nodes.Add(node);
            if (!cells.TryGetValue(cell, out var local)) cells.Add(cell, local = new());
            local.Add(node);
        }
        return new NavGraph(nodes.ToImmutable(), links.ToImmutable());
    }
}
