using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;
using LineCs.Movement;
using LineCs.Navigation;

namespace LineCs.GameCore;

public static class TrainingArena
{
    public static GameSession Create(ulong seed = 1) => new(CreateDefinition(), seed);

    private static readonly Lazy<MatchDefinition> SharedDefinition = new(Build);
    public static MatchDefinition CreateDefinition() => SharedDefinition.Value;

    private static MatchDefinition Build()
    {
        List<SolidBox> boxes =
        [
            new(new(-400, -272, -32), new(400, 272, 0)),
            new(new(-400, -272, 0), new(-384, 272, 128)), new(new(384, -272, 0), new(400, 272, 128)),
            new(new(-384, -272, 0), new(384, -256, 128)), new(new(-384, 256, 0), new(384, 272, 128))
        ];
        foreach (int x in new[] { -80, 80 })
            foreach (int y in new[] { -80, 80 })
                boxes.Add(new SolidBox(new(x - 36, y - 28, 0), new(x + 36, y + 28, 84)));
        var collision = new BoxWorld(boxes);
        var edges = ImmutableArray.CreateBuilder<Edge>();
        var triangles = ImmutableArray.CreateBuilder<Triangle>();
        foreach (var box in boxes)
            AddGeometry(box, edges, triangles);
        var identity = new MapIdentity("Grid Yard (synthetic)", "procedural boxes", "grid-yard-v1", null, null);
        var scene = new SceneGeometry(identity, edges.ToImmutable(), triangles.ToImmutable(), collision, NavRoutes.Verify(collision, CandidateGraph(collision)));
        var spawns = ImmutableArray.CreateBuilder<SpawnPoint>();
        var pickups = ImmutableArray.CreateBuilder<ItemView>();
        foreach (var team in new[] { Team.T, Team.CT })
        {
            int side = team == Team.T ? -1 : 1;
            foreach (int y in new[] { 0, -96, 96, -192, 192 })
            {
                spawns.Add(new SpawnPoint(team, new Vector3(side * 288, y, 36), team == Team.T ? 0 : MathF.PI));
                pickups.Add(new ItemView(pickups.Count, new Vector3(side * 232, y, 4), "carbine"));
            }
        }
        return new MatchDefinition(scene, "grid-yard-skirmish-v1", spawns.ToImmutable(), pickups.ToImmutable());
    }

    private static NavGraph CandidateGraph(ICollision collision)
    {
        var nodes = ImmutableArray.CreateBuilder<NavNode>();
        var links = ImmutableArray.CreateBuilder<NavLink>();
        for (int x = -320; x <= 320; x += 64)
            for (int y = -192; y <= 192; y += 64)
            {
                var center = new Vector3(x, y, 36);
                if (!collision.TraceHull(center, center, Stance.Stand).StartSolid)
                    nodes.Add(new NavNode(nodes.Count, center));
            }
        foreach (var from in nodes)
            foreach (var to in nodes)
            {
                if (Vector3.DistanceSquared(from.Center, to.Center) != 64 * 64) continue;
                var trace = collision.TraceHull(from.Center, to.Center, Stance.Stand);
                if (!trace.StartSolid && !trace.AllSolid && trace.Fraction == 1)
                    links.Add(new NavLink(from.Id, to.Id, Stance.Stand, false));
            }
        return new NavGraph(nodes.ToImmutable(), links.ToImmutable());
    }

    private static void AddGeometry(SolidBox box, ImmutableArray<Edge>.Builder edges, ImmutableArray<Triangle>.Builder tris)
    {
        Vector3[] p = new Vector3[8];
        for (int i = 0; i < 8; i++)
            p[i] = new Vector3((i & 1) != 0 ? box.Max.X : box.Min.X,
                (i & 2) != 0 ? box.Max.Y : box.Min.Y, (i & 4) != 0 ? box.Max.Z : box.Min.Z);
        for (int i = 0; i < 8; i++)
            foreach (int mask in new[] { 1, 2, 4 })
                if ((i & mask) == 0) edges.Add(new Edge(p[i], p[i | mask]));
        int[][] faces = [[0,2,3,1], [4,5,7,6], [0,4,6,2], [1,3,7,5], [0,1,5,4], [2,6,7,3]];
        foreach (var f in faces)
        {
            tris.Add(new Triangle(p[f[0]], p[f[1]], p[f[2]]));
            tris.Add(new Triangle(p[f[0]], p[f[2]], p[f[3]]));
        }
    }
}
