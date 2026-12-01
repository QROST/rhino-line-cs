using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;
using LineCs.Objective;

namespace LineCs.GameCore;

public sealed partial class GameSession
{
    private DemolitionRound? demolition;
    private Participant[]? participants;
    private ImmutableArray<ItemView> siteMarkers;
    public ObjectiveSnapshot? ObjectiveState => demolition?.State;

    private void StartObjective()
    {
        if (Definition.Demolition is not { } setup) return;
        participants ??= new Participant[fighters.Length];
        if (siteMarkers.IsDefault)
            siteMarkers = setup.Sites.Select((s, i) => new ItemView(-i - 1, GroundMarker(s.Center), "site-" + s.Name)).ToImmutableArray();
        string? AuthorizedSite(Vector3 center)
        {
            var name = setup.SiteAt(center);
            return name is "A" or "B" ? name : null;
        }
        var attackers = Enumerable.Range(0, fighters.Length).Where(i => Definition.Spawns[i].Team == Team.T).ToArray();
        int initial = Array.IndexOf(attackers, setup.CarrierId);
        int carrier = attackers[(int)(((long)initial + round - 1) % attackers.Length)];
        demolition = new DemolitionRound(setup.Profile, AuthorizedSite, Participants(setup), carrier, CanReach);
    }
    private bool CanReach(Vector3 a, Vector3 b)
    {
        var trace = Definition.Scene.Collision.TraceRay(a, b);
        return !trace.StartSolid && !trace.AllSolid && trace.Fraction >= 1;
    }
    private Participant[] Participants(DemolitionSetup setup)
    {
        var roster = participants!;
        for (int i = 0; i < fighters.Length; i++)
            roster[i] = new Participant(i, Definition.Spawns[i].Team, fighters[i].Motion.Center, fighters[i].Health > 0,
                commands[i].Held.HasFlag(Buttons.Use), setup.HasKit(i));
        return roster;
    }
    private string UpdateObjective()
    {
        var previous = demolition!.State;
        var current = demolition.Step(Participants(Definition.Demolition!));
        if (previous.Phase != current.Phase || previous.Carrier != current.Carrier)
            events.Add(new MatchEvent("c4-" + current.Phase.ToString().ToLowerInvariant(), current.Carrier ?? -1));
        return current.Result switch
        {
            RoundResult.Live => "",
            RoundResult.CTElimination or RoundResult.Defused or RoundResult.TimeExpired => "CT",
            RoundResult.TElimination or RoundResult.Exploded => "T",
            RoundResult.Draw => "draw",
            _ => throw new InvalidOperationException("Unhandled demolition result.")
        };
    }

    private (Vector3? Goal, bool Use, bool Priority) ObjectiveOrder(int id)
    {
        if (demolition == null || Definition.Demolition is not { } setup) return default;
        var actor = fighters[id];
        var state = demolition.State;
        var team = Definition.Spawns[id].Team;
        int carrier = state.Carrier ?? setup.CarrierId;
        int siteIndex = (int)((Seed % 2 + (uint)(round - 1) + (uint)botMemory[carrier].Patrol) % 2);
        var target = setup.Sites[siteIndex].Center;
        if (state.Phase == DevicePhase.Carried)
        {
            if (state.Carrier == id)
            {
                bool inSite = setup.SiteAt(actor.Motion.Center) == setup.Sites[siteIndex].Name;
                return (target, inSite, true);
            }
            if (team == Team.T) return (target, false, false);
            // CTs defend their assigned site until an objective is announced.
            return (setup.Sites[id % 2].Center, false, false);
        }
        if (state.Phase == DevicePhase.Dropped)
        {
            if (team == Team.T) return (DeviceStandingCenter(state.Center), false, true);
            return (setup.Sites[id % 2].Center, false, false);
        }
        if (state.Phase == DevicePhase.Planted)
        {
            var site = setup.Sites.First(s => s.Name == state.Site);
            if (team == Team.T) return (site.Center, false, false);
            bool inReach = Vector3.DistanceSquared(actor.Motion.Center, state.Center) <= setup.Profile.UseRange * setup.Profile.UseRange
                && CanReach(actor.Motion.Center, state.Center);
            return (DeviceStandingCenter(state.Center), inReach, true);
        }
        return default;
    }

    private Vector3 GroundMarker(Vector3 center)
    {
        var low = center - Vector3.UnitZ * 96;
        var ray = Definition.Scene.Collision.TraceRay(center, low);
        return !ray.StartSolid && !ray.AllSolid && ray.Fraction < 1
            ? Vector3.Lerp(center, low, ray.Fraction) + Vector3.UnitZ * 3 : center;
    }

    private Vector3 DeviceStandingCenter(Vector3 center)
    {
        // The objective stores its carrier's center, which can be crouched or airborne.
        // Use the same padded hull contact as movement when locating a standing destination.
        var shape = CharacterShapeProfile.GoldSrc;
        var start = center;
        var down = Vector3.UnitZ * 96;
        var world = Definition.Scene.Collision;
        var support = world.TraceHull(start, start - down, Stance.Stand);
        if (support.StartSolid)
        {
            start += Vector3.UnitZ * (shape.StandHalfHeight - shape.CrouchHalfHeight);
            support = world.TraceHull(start, start - down, Stance.Stand);
        }
        return !support.StartSolid && !support.AllSolid && support.Fraction < 1 && support.Normal.Z >= shape.WalkableNormalZ
            ? start - down * support.Fraction : center;
    }

    private void AddObjectiveItems(ImmutableArray<ItemView>.Builder items)
    {
        if (demolition == null) return;
        items.AddRange(siteMarkers);
        var s = demolition.State;
        if (s.Phase is DevicePhase.Carried or DevicePhase.Dropped or DevicePhase.Planted)
            items.Add(new ItemView(-3, s.Phase == DevicePhase.Carried ? s.Center : GroundMarker(s.Center),
                "c4-" + s.Phase.ToString().ToLowerInvariant()));
    }

    private string ObjectiveHud()
    {
        if (demolition == null || Definition.Demolition is not { } setup) return "";
        var s = demolition.State;
        if (s.Result != RoundResult.Live) return $"C4 · {s.Result}";
        if (s.Progress > 0 && s.Interactor is int user)
        {
            int needed = s.Phase == DevicePhase.Carried ? setup.Profile.PlantTicks
                : setup.HasKit(user) ? setup.Profile.KitTicks : setup.Profile.DefuseTicks;
            string action = s.Phase == DevicePhase.Carried ? "plant" : "defuse";
            return $"C4 · {action} #{user} {s.Progress}/{needed}";
        }
        return s.Phase switch
        {
            DevicePhase.Carried => $"C4 · carrier #{s.Carrier} · hold Use inside A/B",
            DevicePhase.Dropped => "C4 · dropped",
            DevicePhase.Planted => $"C4 · {s.Site} · {Math.Max(0, (s.FuseDeadline!.Value - s.Tick + 59) / 60)} s · hold Use near C4",
            _ => $"C4 · {s.Phase}"
        };
    }

    private void WriteObjectiveState(BinaryWriter w)
    {
        if (demolition == null) return;
        var state = demolition.State;
        w.Write(state.Tick); w.Write((int)state.Phase); w.Write((int)state.Result);
        w.Write(state.Carrier ?? -1); CanonicalDigest.Write(w, state.Center);
        w.Write(state.Site ?? ""); w.Write(state.Interactor ?? -1); w.Write(state.Progress);
        w.Write(state.FuseDeadline ?? -1);
        if (state.Phase == DevicePhase.Carried && state.Progress > 0)
            w.Write(Definition.Demolition!.SiteAt(state.Center) ?? "");
    }
}
