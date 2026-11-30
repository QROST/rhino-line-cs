using System.Numerics;
using LineCs.Contracts;
using LineCs.MapCompiler;
using LineCs.Movement;
using LineCs.Navigation;

internal sealed record RouteReceipt(string Team, bool Arrived, int CrossedLegs, int PlannedLegs, int Ticks,
    float LowestCenterZ, float HighestCenterZ, int? StoppedAtNode);
internal sealed record SiteReceipt(string? Target, int Model, int InsideNodes, int? Endpoint,
    bool AllSpawnsReachAndReturn, RouteReceipt[] Routes);

internal static class SiteChecks
{
    internal static SiteReceipt[] Measure(GoldSrcMap map, NavGraph nav, RoutePlanner planner,
        List<(string Team,int Node,CharacterState Spawn)> attached)
    {
        var receipts=new List<SiteReceipt>();
        var links=nav.Links.Where(l=>l.TraversalVerified).ToLookup(l=>(l.From,l.To));
        var nodes=nav.Nodes.ToDictionary(n=>n.Id,n=>n.Center);
        for (int i=0;i<map.TriggerVolumes.Length;i++)
        {
            var site=map.TriggerVolumes[i];
            if (site.ClassName!="func_bomb_target") continue;
            var inside=nav.Nodes.Where(n=>map.InsideTrigger(i,n.Center)).ToArray();
            Vector3 centroid=inside.Length>0 ? inside.Aggregate(Vector3.Zero,(sum,n)=>sum+n.Center)/inside.Length : default;
            var end=inside.OrderBy(n=>Vector3.DistanceSquared(n.Center,centroid)).Select(n=>(int?)n.Id)
                .FirstOrDefault(id=>attached.Count>0 && attached.Select(a=>a.Node).Distinct().All(a=>
                    planner.Find(a,id!.Value).Length>0 && planner.Find(id.Value,a).Length>0));
            var routes=new List<RouteReceipt>();
            if (end is int endpoint)
            foreach (var player in attached.DistinctBy(a=>a.Team))
            {
                var route=planner.Find(player.Node,endpoint);
                var state=player.Spawn;
                float low=state.Center.Z, high=low;
                int ticks=0, completed=0;
                int? stopped=null;
                for (int k=0;k<route.Length;k++)
                {
                    Stance posture=k==0 ? Stance.Stand : links[(route[k-1],route[k])].OrderBy(l=>l.Posture).First().Posture;
                    Vector3 target=nodes[route[k]] - Vector3.UnitZ * (CharacterShapeProfile.GoldSrc.StandHalfHeight -
                        CharacterShapeProfile.GoldSrc.HalfHeight(posture));
                    bool reached=false;
                    for (int t=0;t<180;t++)
                    {
                        Vector3 d=target-state.Center;
                        var flat=new Vector2(d.X,d.Y);
                        if (flat.LengthSquared()<=.01f && Math.Abs(d.Z)<=2 && state.Grounded && state.Posture==posture)
                        { reached=true; break; }
                        var velocity=flat.LengthSquared()>0 ? Vector2.Normalize(flat)*MathF.Min(180,flat.Length()*60) : Vector2.Zero;
                        state=CharacterController.Step(map.Geometry.Collision,state,velocity,false,posture==Stance.Crouch);
                        low=Math.Min(low,state.Center.Z); high=Math.Max(high,state.Center.Z); ticks++;
                    }
                    if (!reached)
                    {
                        Console.Error.WriteLine($"stopped {player.Team} {route[Math.Max(0,k-1)]}->{route[k]} previous={nodes[route[Math.Max(0,k-1)]]} target={target} actual={state.Center} pose={posture}/{state.Posture} grounded={state.Grounded} point={map.Geometry.Collision.TraceHull(state.Center,state.Center,posture)}");
                        stopped=route[k];
                        break;
                    }
                    completed++;
                }
                routes.Add(new(player.Team,stopped is null && map.InsideTrigger(i,state.Center),completed,
                    route.Length,ticks,low,high,stopped));
            }
            receipts.Add(new(site.Properties.GetValueOrDefault("target"),site.Model!.Value,inside.Length,end,
                end.HasValue,routes.ToArray()));
        }
        return receipts.ToArray();
    }
}
