using System.Numerics;
using LineCs.Contracts;
using LineCs.MapCompiler;
using LineCs.Movement;
using LineCs.Navigation;

internal sealed record RouteReceipt(string Team, bool Arrived, int CrossedLegs, int PlannedLegs, int Ticks,
    float LowestCenterZ, float HighestCenterZ, int RampSupportTicks, int RaisedSteps, int LoweredSteps, int? StoppedAtNode);
internal sealed record SiteReceipt(string? Target, int Model, int InsideNodes, int? Endpoint,
    bool AllSpawnsReachAndReturn, RouteReceipt[] Routes);
internal sealed record StackedRoute(int LowerNode, int UpperNode, float X, float Y, float LowerCenterZ,
    float UpperCenterZ, float VerticalRayFraction, RouteReceipt Up, RouteReceipt Back);

internal sealed class MapRouteChecks(GoldSrcMap map, NavGraph nav, RoutePlanner planner)
{
    private readonly ILookup<(int,int),NavLink> links=nav.Links.Where(l=>l.TraversalVerified).ToLookup(l=>(l.From,l.To));
    private readonly Dictionary<int,Vector3> nodes=nav.Nodes.ToDictionary(n=>n.Id,n=>n.Center);

    internal SiteReceipt[] Sites(List<(string Team,int Node,CharacterState Spawn)> attached)
    {
        var receipts=new List<SiteReceipt>();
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
                var state=player.Spawn;
                var trip=Drive(ref state,player.Node,endpoint,player.Team);
                routes.Add(trip with { Arrived=trip.Arrived && map.InsideTrigger(i,state.Center) });
            }
            receipts.Add(new(site.Properties.GetValueOrDefault("target"),site.Model!.Value,inside.Length,end,
                end.HasValue,routes.ToArray()));
        }
        return receipts.ToArray();
    }

    internal StackedRoute? CheckStack(int reachableFrom)
    {
        // Stable node order. Choose the first reachable, vertically occluded pair
        // sharing exactly the same XY lattice point, before attempting either walk.
        foreach (var column in nav.Nodes.GroupBy(n=>(n.Center.X,n.Center.Y)).Where(g=>g.Count()>1))
        foreach (var lower in column.OrderBy(n=>n.Center.Z))
        foreach (var upper in column.OrderBy(n=>n.Center.Z))
        {
            if (upper.Center.Z-lower.Center.Z<72) continue;
            Trace screen=map.Geometry.Collision.TraceRay(lower.Center,upper.Center);
            if (screen.StartSolid || screen.Fraction>=1 ||
                map.Geometry.Collision.TraceHull(lower.Center,lower.Center,Stance.Stand).StartSolid ||
                map.Geometry.Collision.TraceHull(upper.Center,upper.Center,Stance.Stand).StartSolid) continue;
            if (planner.Find(reachableFrom,lower.Id).IsEmpty || planner.Find(lower.Id,upper.Id).IsEmpty ||
                planner.Find(upper.Id,lower.Id).IsEmpty) continue;
            var state=new CharacterState(lower.Center,Vector3.Zero,Stance.Stand,true);
            var up=Drive(ref state,lower.Id,upper.Id,"out");
            var back=Drive(ref state,upper.Id,lower.Id,"return");
            return new(lower.Id,upper.Id,column.Key.X,column.Key.Y,lower.Center.Z,upper.Center.Z,
                screen.Fraction,up,back);
        }
        return null;
    }

    private RouteReceipt Drive(ref CharacterState state,int from,int to,string name)
    {
        var route=planner.Find(from,to);
        float low=state.Center.Z, high=low;
        int ticks=0, completed=0, ramps=0, raised=0, lowered=0;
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
                var prior=state;
                state=CharacterController.Step(map.Geometry.Collision,state,velocity,false,posture==Stance.Crouch);
                low=Math.Min(low,state.Center.Z); high=Math.Max(high,state.Center.Z); ticks++;
                if (!state.Grounded || !prior.Grounded || state.Posture!=prior.Posture) continue;
                var support=map.Geometry.Collision.TraceHull(state.Center,state.Center-Vector3.UnitZ*2,posture);
                if (support.Fraction>=1 || support.StartSolid) continue;
                if (support.Normal.Z is >= .7f and < .999f) { ramps++; continue; }
                float dz=state.Center.Z-prior.Center.Z;
                if (dz is > 2 and <=18.1f) raised++;
                if (dz is < -2 and >=-18.1f) lowered++;
            }
            if (!reached) { stopped=route[k]; break; }
            completed++;
        }
        return new(name,route.Length>0 && stopped is null,completed,route.Length,ticks,low,high,ramps,raised,lowered,stopped);
    }
}
