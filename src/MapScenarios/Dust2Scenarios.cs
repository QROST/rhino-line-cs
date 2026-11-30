using System.Collections.Immutable;
using System.Diagnostics;
using System.Numerics;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.Navigation;
using LineCs.Objective;

namespace LineCs.MapScenarios;

public sealed record ScenarioCase(string Name, bool Passed, string? Failure, ulong Seed, long Ticks, string? Result,
    string? ReplaySha256, ImmutableArray<SpawnPoint> StartRoster, ObjectiveProfile Timers, double Milliseconds);
public sealed record Dust2ScenarioReport(string MapSha256, string CollisionSha256, string Scope, ImmutableArray<ScenarioCase> Cases)
{
    public bool Passed => Cases.Length > 0 && Cases.All(c => c.Passed);
}
public sealed record OrdinaryRound(ulong Seed, long Ticks, int InitialCarrier, int? PlantTick, string? Site, string Outcome,
    string? Result, float CarrierDistanceMoved, bool ReachedIntermission, double Milliseconds);

public static class Dust2Scenarios
{
    private const string Expected = "15945389528d113562ede0a2c80647ebfa799079ed1c05a25379bcf84e4e9286";
    public static Dust2ScenarioReport Run(MatchDefinition selected)
    {
        RequireSelected(selected);
        var cases = ImmutableArray.CreateBuilder<ScenarioCase>();
        var setup = selected.Demolition!;
        foreach (var site in setup.Sites)
        {
            int index = setup.Sites.IndexOf(site);
            var far = setup.Sites[1-index].Center;
            var near = FindStandingNeighbour(selected, site.Center, 48);
            var ct = Facing(Team.CT, near, site.Center);
            var t = Facing(Team.T, site.Center, near);
            ulong seed = (ulong)index;
            RunCase(cases, selected, $"{site.Name}-release-plant-explode-reset", [t, Facing(Team.CT,far,site.Center)],0,seed,
                s =>
                {
                    s.Step(Buttons.Use);
                    s.Expect(s.State.Progress == 1, "Use must start inside the actual brush");
                    s.Step();
                    s.Expect(s.State.Progress == 0, "release must interrupt");
                    s.Step(Buttons.Use,3);
                    s.Expect(s.State.Phase == DevicePhase.Planted && s.State.Site == site.Name, "wrong planted site or phase");
                    s.Step(Buttons.None,5);
                    s.Expect(s.State.Result == RoundResult.Exploded && s.Game.Snapshot.Outcome == "T", "fuse lost to ordinary clock");
                    s.Step(Buttons.None,2);
                    s.Expect(s.Game.Snapshot.Round == 2 && s.State is { Phase:DevicePhase.Carried, Progress:0, FuseDeadline:null, Tick:0 }
                        && s.Game.Snapshot.Actors.All(a=>a.Health==100), "round restart left objective or damage state");
                }, roundTicks:6);
            RunCase(cases, selected, $"{site.Name}-last-T-defuse-fuse-tie", [ct,t],1,seed,
                s =>
                {
                    s.Step(Buttons.None,3);
                    s.Expect(s.State.Phase == DevicePhase.Planted && s.State.Site == site.Name, "T bot failed to plant");
                    s.Step(Buttons.Fire | Buttons.Use);
                    s.Expect(s.Game.Snapshot.Actors[1].Health == 0 && s.State.Result == RoundResult.Live && s.State.Progress == 1,
                        "last T death changed planted round or did not register");
                    s.Step(Buttons.Use,4);
                    s.Expect(s.State.Result == RoundResult.Defused && s.State.Tick == s.State.FuseDeadline && s.Game.Snapshot.Outcome == "CT",
                        "same-tick defuse/fuse ordering");
                }, roundTicks:4);
            RunCase(cases, selected, $"{site.Name}-defuse-release-restart", [ct,t],1,seed,
                s =>
                {
                    s.Step(Buttons.None,3);
                    s.Step(Buttons.Use,2);
                    s.Expect(s.State.Progress==2, "CT did not start defusing");
                    s.Step();
                    s.Expect(s.State.Progress==0 && s.State.Interactor==null, "release failed to clear defuse interaction");
                    s.Step(Buttons.Use,4);
                    s.Expect(s.State.Phase==DevicePhase.Planted && s.State.Progress==4, "old defuse progress leaked");
                    s.Step(Buttons.Use);
                    s.Expect(s.State.Result==RoundResult.Defused, "fresh defuse did not complete");
                }, fuseTicks:14);
            RunCase(cases, selected, $"{site.Name}-death-on-final-plant-tick", [ct,t],1,seed,
                s =>
                {
                    s.Step(Buttons.None,2);
                    s.Expect(s.State.Progress == 2, "bot did not start plant");
                    s.Step(Buttons.Fire);
                    s.Expect(s.State.Result == RoundResult.CTElimination && s.State.FuseDeadline == null, "plant completed after lethal hit");
                });
            var backup = FindStandingNeighbour(selected, site.Center, 108);
            RunCase(cases, selected, $"{site.Name}-death-drop-physical-recovery", [ct,t,Facing(Team.T,backup,site.Center)],1,seed,
                s =>
                {
                    s.Step(Buttons.Fire);
                    s.Expect(s.State.Phase == DevicePhase.Dropped && s.Game.Snapshot.Items.Any(i=>i.Kind=="c4-dropped"),
                        "carrier death did not leave a recoverable marker");
                    for (int i = 0; i < 120 && s.State.Phase==DevicePhase.Dropped; i++) s.Step();
                    s.Expect(s.State.Carrier == 2 && s.State.Phase == DevicePhase.Carried
                        && Vector3.Distance(backup,s.Game.Snapshot.Actors[2].Center) > 50, "teammate failed to approach and take device");
                }, roundTicks:150);
            RunCase(cases, selected, $"{site.Name}-CT-eliminated", [t,ct],0,seed,
                s =>
                {
                    s.Step(Buttons.Fire);
                    s.Expect(s.State.Result == RoundResult.TElimination && s.Game.Snapshot.Outcome == "T", "CT elimination did not settle");
                });
        }
        var outside = selected.Spawns.First(s=>s.Team == Team.T && setup.SiteAt(s.Center) == null);
        var defender = selected.Spawns.First(s=>s.Team == Team.CT);
        RunCase(cases, selected, "authored-spawn-outside-both-sites", [outside,defender],0,0,
            s =>
            {
                s.Step(Buttons.Use,5);
                s.Expect(s.State.Progress == 0 && s.State.FuseDeadline == null && s.State.Result == RoundResult.TimeExpired
                    && s.Game.Snapshot.Outcome == "CT", "outside use or unplanted timeout");
            }, roundTicks:5);
        return new Dust2ScenarioReport(selected.Scene.Identity.Sha256!, ((ICollisionIdentity)selected.Scene.Collision).CollisionSha256,
            "Selected GoldSrc BSP; declared near-site rosters and accelerated timers; normal input/movement/damage/round pipeline",
            cases.ToImmutable());
    }

    public static OrdinaryRound ObserveOrdinary(MatchDefinition selected, ulong seed)
    {
        RequireSelected(selected);
        var elapsed = Stopwatch.StartNew();
        var game = new GameSession(selected,seed);
        int carrier = game.ObjectiveState!.Carrier!.Value;
        var start = game.Snapshot.Actors[carrier].Center;
        float travelled = 0;
        var last = start;
        int? planted = null;
        string? site = null;
        int budget = selected.Demolition!.Profile.RoundTicks + selected.Demolition.Profile.FuseTicks + 1;
        while (game.Snapshot.Tick < budget && game.Snapshot.Phase == "live")
        {
            game.Step(default);
            var now = game.Snapshot.Actors[carrier].Center;
            travelled += Vector3.Distance(last,now);
            last = now;
            if (planted == null && game.ObjectiveState!.Phase == DevicePhase.Planted)
            {
                planted = checked((int)game.Snapshot.Tick);
                site = game.ObjectiveState.Site;
            }
        }
        return new OrdinaryRound(seed,game.Snapshot.Tick,carrier,planted,site,game.Snapshot.Outcome,
            game.ObjectiveState.Result.ToString(),travelled,game.Snapshot.Phase=="round-over",elapsed.Elapsed.TotalMilliseconds);
    }

    private static void RequireSelected(MatchDefinition m)
    {
        if (m.Demolition == null || m.Scene.Identity.Name != "de_dust2"
            || !Expected.Equals(m.Scene.Identity.Sha256, StringComparison.OrdinalIgnoreCase) || m.Scene.Collision is not ICollisionIdentity)
            throw new ArgumentException("Dust2Scenarios requires the selected Dust2 map, its physical collision and trigger binding.");
    }

    private sealed class Driver(GameSession game)
    {
        internal GameSession Game => game;
        internal ObjectiveSnapshot State => game.ObjectiveState!;
        internal List<InputCommand> Inputs { get; } = [];
        internal string? LastResult { get; private set; }
        internal void Step(Buttons held = Buttons.None, int count = 1)
        {
            var input = new InputCommand(held,0,0);
            for (int i = 0; i < count; i++)
            {
                Inputs.Add(input);
                game.Step(input);
                if (State.Result != RoundResult.Live) LastResult = State.Result.ToString();
            }
        }
        internal void Expect(bool condition,string message)
        {
            if (!condition) throw new InvalidOperationException($"{message} at tick {Game.Snapshot.Tick}: {State}");
        }
    }

    private static void RunCase(ImmutableArray<ScenarioCase>.Builder cases, MatchDefinition selected, string name,
        ImmutableArray<SpawnPoint> roster, int carrier, ulong seed, Action<Driver> work, int roundTicks = 30, int fuseTicks = 5)
    {
        var timers = new ObjectiveProfile(roundTicks,3,fuseTicks,5,3,24,72);
        var match = selected with {
            RulesId = $"dust2-scenario-v1/{name}", Spawns = roster, LocalActorId = 0, Pickups = [],
            RuleProfile = selected.Rules with { IntermissionTicks=2, SpawnAmmo=4, ShotDamage=100, BotReactionTicks=3000 },
            Demolition = selected.Demolition! with { Profile=timers, CarrierId=carrier, KitActorIds=[] }
        };
        var sw = Stopwatch.StartNew();
        var d = new Driver(new GameSession(match,seed));
        string? sha = null, failure = null;
        try
        {
            work(d);
            var replay = ReplayTape.Record(new GameSession(match,seed),d.Inputs);
            var restored = replay.Verify(match);
            d.Expect(restored.Snapshot.Tick == d.Game.Snapshot.Tick && restored.ObjectiveState == d.Game.ObjectiveState,
                "replayed objective differs from first execution");
            sha = replay.FinalStateSha256;
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or InvalidOperationException)
        {
            failure = e.Message;
        }
        cases.Add(new ScenarioCase(name,failure==null,failure,seed,d.Game.Snapshot.Tick,d.LastResult,sha,roster,timers,sw.Elapsed.TotalMilliseconds));
    }

    private static SpawnPoint Facing(Team team,Vector3 center, Vector3 towards) =>
        new(team,center,MathF.Atan2(towards.Y-center.Y,towards.X-center.X));

    private static Vector3 FindStandingNeighbour(MatchDefinition match, Vector3 anchor, float distance)
    {
        var world = match.Scene.Collision;
        for (int angle = 0; angle < 16; angle++)
        {
            float radians = angle * 2 * MathF.PI / 16;
            var xy = new Vector3(MathF.Cos(radians),MathF.Sin(radians),0) * distance;
            var start = anchor + xy + Vector3.UnitZ*12;
            var end = start - Vector3.UnitZ*24;
            var floor = world.TraceHull(start,end,Stance.Stand);
            if (floor.StartSolid || floor.AllSolid || floor.Fraction >= 1 || floor.Normal.Z < CharacterShapeProfile.GoldSrc.WalkableNormalZ) continue;
            var point = Vector3.Lerp(start,end,floor.Fraction);
            var visibility = world.TraceRay(point+Vector3.UnitZ*22,anchor+Vector3.UnitZ*22);
            if (!visibility.StartSolid && !visibility.AllSolid && visibility.Fraction == 1
                && NavRoutes.CanWalk(world,anchor,point,Stance.Stand)) return point;
        }
        throw new InvalidOperationException("No supported near-site roster placement with verified access and line of sight.");
    }
}
