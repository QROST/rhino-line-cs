using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;
using LineCs.Navigation;

namespace LineCs.GameCore;

internal readonly record struct Waypoint(Vector3 Center, Stance Posture);

internal sealed class BotNavigator
{
    private readonly SceneGeometry scene;
    private readonly RoutePlanner planner;
    private readonly Dictionary<int, Vector3> positions;
    private readonly Dictionary<(int, int), Stance> posture;

    public BotNavigator(SceneGeometry scene)
    {
        this.scene = scene;
        planner = new RoutePlanner(scene.Navigation);
        positions = scene.Navigation.Nodes.ToDictionary(n => n.Id, n => n.Center);
        posture = scene.Navigation.Links.Where(l => l.TraversalVerified)
            .GroupBy(l => (l.From, l.To)).ToDictionary(g => g.Key, g => g.Min(l => l.Posture));
    }

    public ImmutableArray<Waypoint> Find(Vector3 start, Vector3 goal)
    {
        if (NavRoutes.CanWalk(scene.Collision, start, goal, Stance.Stand))
            return [new Waypoint(goal, Stance.Stand)];

        // Connect off-graph actor/item positions with the same controller used for authored links.
        var starts = AccessibleNodes(start, outbound: true);
        var ends = AccessibleNodes(goal, outbound: false);
        foreach (int first in starts)
            foreach (int last in ends)
            {
                var path = planner.Find(first, last);
                if (path.IsEmpty) continue;
                var route = ImmutableArray.CreateBuilder<Waypoint>(path.Length + 1);
                route.Add(new Waypoint(positions[first], Stance.Stand));
                for (int i = 1; i < path.Length; i++)
                    route.Add(new Waypoint(positions[path[i]], posture[(path[i - 1], path[i])]));
                route.Add(new Waypoint(goal, Stance.Stand));
                return route.MoveToImmutable();
            }
        return [];
    }

    private int[] AccessibleNodes(Vector3 endpoint, bool outbound) =>
        scene.Navigation.Nodes.OrderBy(n => Vector3.DistanceSquared(n.Center, endpoint)).ThenBy(n => n.Id)
            .Take(6).Where(n => outbound
                ? NavRoutes.CanWalk(scene.Collision, endpoint, n.Center, Stance.Stand)
                : NavRoutes.CanWalk(scene.Collision, n.Center, endpoint, Stance.Stand))
            .Select(n => n.Id).ToArray();
}
