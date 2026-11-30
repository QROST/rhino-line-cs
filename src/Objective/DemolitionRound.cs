using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;

namespace LineCs.Objective;

public enum DevicePhase { Carried, Dropped, Planted, Defused, Exploded }
public enum RoundResult { Live, TElimination, CTElimination, Defused, Exploded, TimeExpired, Draw }
public readonly record struct Participant(int Id, Team Team, Vector3 Center, bool Alive, bool UseHeld, bool HasKit = false);
public sealed record ObjectiveProfile(int RoundTicks, int PlantTicks, int FuseTicks, int DefuseTicks, int KitTicks,
    float PickupRange, float UseRange)
{
    // Explicit first-play profile in simulation ticks; geometry is supplied by the selected map.
    public static ObjectiveProfile Standard => new(120*60, 3*60, 35*60, 10*60, 5*60, 44, 64);
}
public sealed record ObjectiveSnapshot(long Tick, DevicePhase Phase, int? Carrier, Vector3 Center, string? Site,
    int? Interactor, int Progress, long? FuseDeadline, RoundResult Result);

// Called once after movement/damage for this tick. Site query must test the actual gameplay volume.
public sealed class DemolitionRound
{
    private readonly ObjectiveProfile rules;
    private readonly Func<Vector3,string?> siteAt;
    private readonly Func<Vector3,Vector3,bool> canReach;
    private readonly ImmutableDictionary<int,Team> roster;
    private ImmutableHashSet<int> eliminated = [];
    private string? workingSite;
    public ObjectiveSnapshot State { get; private set; }

    public DemolitionRound(ObjectiveProfile rules, Func<Vector3,string?> siteAt, IEnumerable<Participant> players, int carrier,
        Func<Vector3,Vector3,bool>? canReach = null)
    {
        if (new[]{rules.RoundTicks,rules.PlantTicks,rules.FuseTicks,rules.DefuseTicks,rules.KitTicks}.Any(n=>n<=0)
            || !float.IsFinite(rules.PickupRange) || !float.IsFinite(rules.UseRange) || rules.PickupRange<=0 || rules.UseRange<=0)
            throw new ArgumentException("Invalid objective profile");
        this.rules = rules;
        this.siteAt = siteAt;
        this.canReach = canReach ?? ((_, _) => true);
        var initial = players.ToArray();
        roster = initial.ToImmutableDictionary(p=>p.Id,p=>p.Team);
        if (initial.Any(p=>!p.Alive || !Finite(p.Center)) || !initial.Any(p=>p.Team==Team.CT) ||
            !initial.Any(p=>p.Id==carrier && p.Team==Team.T)) throw new ArgumentException("Invalid round roster or carrier");
        State = new(0,DevicePhase.Carried,carrier,initial.Single(p=>p.Id==carrier).Center,null,null,0,null,RoundResult.Live);
    }

    public ObjectiveSnapshot Step(IReadOnlyList<Participant> players)
    {
        if (State.Result!=RoundResult.Live) return State;
        if (players.Count!=roster.Count || players.Select(p=>p.Id).Distinct().Count()!=roster.Count ||
            players.Any(p=>!roster.TryGetValue(p.Id,out var team) || team!=p.Team || !Finite(p.Center) || (p.Alive && eliminated.Contains(p.Id))))
            throw new ArgumentException("Tick must contain the same roster, including eliminated participants");
        eliminated = eliminated.Union(players.Where(p=>!p.Alive).Select(p=>p.Id));
        var s = State with { Tick=State.Tick+1 };
        if (s.Carrier is int id)
        {
            var carrier = players.First(p=>p.Id==id);
            s = s with { Center=carrier.Center };
            if (!carrier.Alive)
                s = Clear(s) with { Phase=DevicePhase.Dropped, Carrier=null };
        }
        if (s.Phase==DevicePhase.Dropped)
        {
            var taker = Eligible(players,Team.T,s.Center,rules.PickupRange,false);
            if (taker is Participant t) s = s with { Phase=DevicePhase.Carried,Carrier=t.Id,Center=t.Center };
        }
        if (s.Phase==DevicePhase.Carried)
        {
            var actor = players.First(p=>p.Id==s.Carrier);
            var site = actor.UseHeld ? siteAt(actor.Center) : null;
            if (site==null) s = Clear(s);
            else
            {
                if (workingSite!=site) s = Clear(s);
                workingSite = site;
                s = Advance(s,actor.Id);
                if (s.Progress>=rules.PlantTicks)
                    s = Clear(s) with { Phase=DevicePhase.Planted, Carrier=null, Site=site, FuseDeadline=s.Tick+rules.FuseTicks };
            }
        }
        else if (s.Phase==DevicePhase.Planted)
        {
            var ct = Eligible(players,Team.CT,s.Center,rules.UseRange,true,s.Interactor);
            if (ct is Participant actor)
            {
                s = Advance(s,actor.Id);
                if (s.Progress >= (actor.HasKit ? rules.KitTicks : rules.DefuseTicks))
                    s = Clear(s) with { Phase=DevicePhase.Defused, Result=RoundResult.Defused };
            }
            else s = Clear(s);
            if (s.Result==RoundResult.Live && s.Tick>=s.FuseDeadline)
                s = Clear(s) with { Phase=DevicePhase.Exploded, Result=RoundResult.Exploded };
        }

        var tAlive = players.Any(p=>p.Alive && p.Team==Team.T);
        var ctAlive = players.Any(p=>p.Alive && p.Team==Team.CT);
        if (s.Result==RoundResult.Live)
        {
            var result = (!tAlive && !ctAlive && s.Phase!=DevicePhase.Planted) ? RoundResult.Draw :
                !ctAlive ? RoundResult.TElimination :
                s.Phase==DevicePhase.Planted ? RoundResult.Live :
                !tAlive ? RoundResult.CTElimination :
                s.Tick>=rules.RoundTicks ? RoundResult.TimeExpired : RoundResult.Live;
            s = s with { Result=result };
        }
        return State = s.Result==RoundResult.Live ? s : Clear(s);
    }
    private ObjectiveSnapshot Clear(ObjectiveSnapshot s)
    {
        workingSite=null;
        return s with { Interactor=null,Progress=0 };
    }
    private static ObjectiveSnapshot Advance(ObjectiveSnapshot s,int actor) =>
        s with { Interactor=actor,Progress=s.Interactor==actor ? s.Progress+1 : 1 };
    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    private Participant? Eligible(IReadOnlyList<Participant> roster,Team team,Vector3 center,float range,bool requireUse,int? active=null)
    {
        Participant? best=null;
        float bestDistance=float.PositiveInfinity;
        foreach (var p in roster)
        {
            if (!p.Alive || p.Team!=team || (requireUse && !p.UseHeld)) continue;
            var distance=Vector3.DistanceSquared(p.Center,center);
            if (distance>range*range || !canReach(p.Center,center)) continue;
            if (p.Id==active) return p;
            if (distance<bestDistance || (distance==bestDistance && (best is null || p.Id<best.Value.Id)))
                (best,bestDistance)=(p,distance);
        }
        return best;
    }
}
