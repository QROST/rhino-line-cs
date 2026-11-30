using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;
using LineCs.Movement;

namespace LineCs.Navigation;

// Nodes store a standing-center reference even when a link requires crouching.
public static class NavRoutes
{
    private const float Speed = 180f;
    private const float ArrivalTolerance = 2f;
    private const int MaximumTraversalTicks = 1200;

    public static NavGraph Verify(ICollision world, NavGraph graph)
    {
        var nodes = graph.Nodes.ToDictionary(n => n.Id, n => n.Center);
        return graph with { Links = graph.Links.Select(link => link with {
            TraversalVerified = nodes.TryGetValue(link.From,out var a) && nodes.TryGetValue(link.To,out var b)
                && link.From != link.To && CanWalk(world,a,b,link.Posture)
        }).ToImmutableArray() };
    }

    public static bool CanWalk(ICollision world, Vector3 start, Vector3 target, Stance posture)
    {
        var shape = CharacterShapeProfile.GoldSrc;
        var shift = Vector3.UnitZ * (shape.StandHalfHeight - shape.HalfHeight(posture));
        start -= shift;
        target -= shift;
        if (!Finite(start) || !Finite(target)) return false;
        var arrival = world.TraceHull(target,target-Vector3.UnitZ*2,posture);
        if (arrival.StartSolid || arrival.AllSolid || arrival.Fraction>=1 || arrival.Normal.Z<shape.WalkableNormalZ) return false;
        var support = world.TraceHull(start,start-Vector3.UnitZ*2,posture);
        if (support.StartSolid || support.AllSolid || support.Fraction>=1 || support.Normal.Z<shape.WalkableNormalZ) return false;
        var state = new CharacterState(start,Vector3.Zero,posture,true);
        var distance = Vector3.Distance(start,target);
        int budget = (int)Math.Clamp(Math.Ceiling(distance/(Speed/60f)*2)+30,30,MaximumTraversalTicks);
        for (int i=0;i<budget;i++)
        {
            var remaining = target-state.Center;
            var flat = new Vector2(remaining.X,remaining.Y);
            if (flat.LengthSquared()<=ArrivalTolerance*ArrivalTolerance && MathF.Abs(remaining.Z)<=ArrivalTolerance && state.Grounded)
                return !world.TraceHull(state.Center,state.Center,posture).StartSolid;
            var desired = flat.LengthSquared()>0 ? Vector2.Normalize(flat)*MathF.Min(Speed,flat.Length()*60) : Vector2.Zero;
            var next = CharacterController.Step(world,state,desired,false,posture==Stance.Crouch);
            if (Vector3.DistanceSquared(state.Center,next.Center)<0.000001f && next.Grounded) return false;
            state=next;
        }
        return false;
    }

    private static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
    public static ImmutableArray<int> FindPath(NavGraph graph,int from,int to) => new RoutePlanner(graph).Find(from,to);
}

// Construct once per compiled map. Verified directed links use Euclidean distance in native units.
public sealed class RoutePlanner
{
    private readonly Dictionary<int,Vector3> positions;
    private readonly ILookup<int,int> neighbours;
    public RoutePlanner(NavGraph graph)
    {
        positions = graph.Nodes.ToDictionary(n=>n.Id,n=>n.Center);
        neighbours = graph.Links.Where(l=>l.TraversalVerified && positions.ContainsKey(l.From) && positions.ContainsKey(l.To))
            .OrderBy(l=>l.To).ToLookup(l=>l.From,l=>l.To);
    }

    public ImmutableArray<int> Find(int from,int to)
    {
        if (!positions.ContainsKey(from) || !positions.ContainsKey(to)) return [];
        var frontier = new PriorityQueue<(int Id,float Cost),(float Estimate,int Id)>();
        var cost = new Dictionary<int,float> { [from]=0 };
        var parent = new Dictionary<int,int>();
        frontier.Enqueue((from,0),(Vector3.Distance(positions[from],positions[to]),from));
        while (frontier.TryDequeue(out var step,out _))
        {
            if (step.Cost!=cost[step.Id]) continue;
            if (step.Id==to)
            {
                var route=new List<int>{to};
                while (route[^1]!=from) route.Add(parent[route[^1]]);
                route.Reverse();
                return route.ToImmutableArray();
            }
            foreach (int next in neighbours[step.Id])
            {
                var candidate=step.Cost+Vector3.Distance(positions[step.Id],positions[next]);
                if (cost.TryGetValue(next,out var existing) && existing<=candidate) continue;
                cost[next]=candidate;
                parent[next]=step.Id;
                frontier.Enqueue((next,candidate),(candidate+Vector3.Distance(positions[next],positions[to]),next));
            }
        }
        return [];
    }
}
