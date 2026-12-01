using System.Numerics;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.Movement;

static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
}
static bool Near(float actual, float expected) => MathF.Abs(actual - expected) < 0.02f;
static bool Foot(GameSound s) => s.ActorId == 0 && s.Kind == GameSoundKind.Footstep;
static SpawnPoint At(Team team, float x, float y = 0, float yaw = 0) => new(team, new(x, y, 36), yaw);
static MatchDefinition Arena(SpawnPoint[] spawns, SolidBox[]? cover = null, ArenaRules? rules = null)
{
    SolidBox floor = new(new(-1200,-800,-64), new(1200,800,0));
    var scene = new SceneGeometry(new("feedback", "synthetic", "1", null, null), [], [],
        new BoxWorld(new[] { floor }.Concat(cover ?? [])), new([], []));
    return new(scene, "feedback", [.. spawns], [], RuleProfile: rules ?? new(SpawnAmmo: 2, BotReactionTicks: 5000));
}
static (RenderSnapshot Frame, ShotTrace Shot) FireOnce(MatchDefinition arena, float pitch = 0)
{
    var frame = new GameSession(arena, 1).Step(new(Buttons.Fire, 0, pitch));
    return (frame, frame.RecentShots.Single(s => s.ShooterId == 0));
}

var duel = Arena([At(Team.T, 0), At(Team.CT, 160, yaw: MathF.PI)]);
var head = FireOnce(duel);
Check(head.Shot is { HitActorId: 1, Region: HitRegion.Head, Damage: 100 }
    && head.Frame.Actors[1].Health == 0 && head.Frame.Outcome == "T"
    && Near(head.Shot.Start.X,0) && Near(head.Shot.Start.Z,58) && Near(head.Shot.End.X,152),
    "Player head zone is lethal, with a trace ending on the rendered head surface");
var body = FireOnce(duel, -0.08f);
Check(body.Shot is { HitActorId: 1, Region: HitRegion.Body, Damage: 34 } && body.Frame.Actors[1].Health == 66
    && Near(body.Shot.End.X,153), "Body preserves configured damage and trace endpoint");
var away = FireOnce(Arena([At(Team.T,0,7),At(Team.CT,160,yaw:MathF.PI)]));
var side = FireOnce(Arena([At(Team.T,0,7),At(Team.CT,160,yaw:MathF.PI/2)]));
Check(away.Shot is { HitActorId: -1, Region: HitRegion.None, Damage: 0 } && Near(away.Shot.End.X,4096)
    && side.Shot.Region == HitRegion.Head, "A ray beside the visible head misses; rotating the asymmetric head changes its silhouette");
Console.WriteLine("PASS local head, body, visible silhouette, yaw and range endpoints");

var nearEnemy = FireOnce(Arena([At(Team.T,0),At(Team.CT,240,yaw:MathF.PI),At(Team.CT,160,yaw:MathF.PI)]));
var ally = FireOnce(Arena([At(Team.T,0),At(Team.T,100),At(Team.CT,160,yaw:MathF.PI)]));
Check(nearEnemy.Shot.HitActorId == 2 && nearEnemy.Frame.Actors[1].Health == 100
    && ally.Shot is { HitActorId: 1, Region: HitRegion.Head, Damage: 0 }
    && ally.Frame.Actors.All(a => a.Health == 100), "Only the closest hit counts, including a teammate blocking a ray");
var wall = FireOnce(Arena([At(Team.T,0),At(Team.CT,160,yaw:MathF.PI)], [new(new(70,-40,0),new(75,40,100))]));
Check(wall.Shot is { HitActorId: -1, Region: HitRegion.None, Damage: 0 } && Near(wall.Shot.End.X,70)
    && wall.Frame.Actors[1].Health == 100, "The visible trace and damage both stop at the wall");
Console.WriteLine("PASS nearest character, friendly blocker and opaque world surface");

foreach (bool crouched in new[] { false, true })
{
    var rule = new ArenaRules(SpawnAmmo: 1, ShotDamage: 13, BotReactionTicks: 8);
    var obstacle = new SolidBox(new(20,-48,0), new(26,48,crouched ? 32 : 52));
    var arena = Arena([At(Team.T,0),At(Team.CT,160,yaw:MathF.PI)], [obstacle],rule);
    var game = new GameSession(arena, 1);
    var input = new InputCommand(crouched ? Buttons.Crouch : Buttons.None,0,0);
    for (int i=0; i<60 && game.Snapshot.Outcome.Length==0; i++) game.Step(input);
    var shot = game.Snapshot.RecentShots.Single(s => s.ShooterId == 1);
    var victim = game.Snapshot.Actors[0];
    float scale = crouched ? .5f : 1;
    Check(victim.Health == 0 && shot is { HitActorId: 0, Region: HitRegion.Head, Damage: 100 }
        && shot.End.Z >= victim.Center.Z+18*scale && shot.End.Z <= victim.Center.Z+31*scale,
        $"Bot sees exposed head after body occlusion; stance {victim.Posture}, impact {shot.End}");
}
Console.WriteLine("PASS bot head hit through the visible opening against standing and crouched player");

var timed = new GameSession(duel with { RuleProfile = duel.Rules with { SpawnAmmo = 1 } }, 1);
var first = timed.Step(new(Buttons.Fire, 0, -0.08f));
Check(first.Sounds.Single() == new GameSound(1,0,GameSoundKind.Shot,first.RecentShots.Single().Start), "One sound at source");
for (int i=2; i<=7; i++)
{
    var stable = timed.Step(new(Buttons.Fire,0,0));
    Check(stable.Sounds.IsEmpty && stable.RecentShots.Length == (i<=6 ? 1:0), "One-shot sound, six-tick trace");
}
Check(first.Sounds.Length == 1 && first.RecentShots.Length == 1, "Saved frames stay immutable");
var reset = new GameSession(duel with { RuleProfile = duel.Rules with { IntermissionTicks = 2 } }, 1);
reset.Step(new(Buttons.Fire,0,0));
reset.Step(default);
var next = reset.Step(default);
Check(next.Round == 2 && next.Sounds.IsEmpty && next.RecentShots.IsEmpty && next.Actors[1].Health == 100, "No previous-round event leakage");
var cooling = new GameSession(duel,1);
cooling.Step(new(Buttons.Fire,0,-.08f));
for (int i=2; i<=10; i++)
    Check(cooling.Step(new(Buttons.Fire,0,0)).Sounds.IsEmpty, "Cooldown produces no sound while ammo remains");
Check(cooling.Step(new(Buttons.Fire,0,0)).Sounds is [ { Kind: GameSoundKind.Shot } ], "Next real shot sounds after cooldown");
Console.WriteLine("PASS sound source, no duplicate empty shots, six-tick traces, immutable publication and reset");

var strolling = Arena([At(Team.T,0),At(Team.CT,600,yaw:MathF.PI)], [new(new(148,-48,0),new(152,48,128))]);
var walker = new GameSession(strolling,1);
walker.Step(default);
var positions = new List<Vector3>();
for (int i=0; i<140; i++)
{
    var s = walker.Step(new(Buttons.Forward,0,0));
    foreach (var sound in s.Sounds.Where(Foot))
    {
        Check(sound.Tick == s.Tick && Near(sound.Position.Z,0) && Near(sound.Position.X,s.Actors[0].Center.X), "Foot source and tick");
        positions.Add(sound.Position);
    }
}
Check(positions.Count == 1 && Near(positions[0].X,72) && Near(walker.Snapshot.Actors[0].Center.X,132),
    "Distance controls footsteps even if forward stays held against a wall");
var airborne = new GameSession(duel,1);
airborne.Step(default);
for (int i=0; i<35; i++)
{
    var s = airborne.Step(new(Buttons.Forward | (i == 0 ? Buttons.Jump : 0),0,0));
    Check(s.Actors[0].Center.Z > 36 && !s.Sounds.Any(Foot), "No airborne footsteps");
}
var crouchWalk = new GameSession(duel,1);
crouchWalk.Step(default);
for (int i=1; i<=30; i++)
{
    var s = crouchWalk.Step(new(Buttons.Crouch | Buttons.Forward,0,0));
    Check(s.Sounds.Any(Foot) == (i==29), "Slower crouch cadence tracks actual displacement");
}
var botWalk = new GameSession(duel with { RuleProfile = new(SpawnAmmo: 0), Pickups = [new(9,new(360,0,4),"carbine")] }, 1);
bool heardBot = false;
for (int i=0; i<55; i++)
{
    var s = botWalk.Step(default);
    foreach (var sound in s.Sounds.Where(s => s.Kind == GameSoundKind.Footstep))
    {
        Check(sound.ActorId == 1 && Near(sound.Position.X,s.Actors[1].Center.X), "A moving bot emits at its own feet");
        heardBot = true;
    }
}
Check(heardBot, "Bot produced footsteps on its route");
var shortRounds = new GameSession(duel with { RuleProfile = new(RoundTicks: 15, IntermissionTicks: 1) }, 1);
for (int i=0; i<31; i++)
    Check(!shortRounds.Step(new(Buttons.Forward,0,0)).Sounds.Any(Foot), "Another round cannot inherit an incomplete stride");
Console.WriteLine("PASS player and bot footsteps, crouch pace, airborne, blocked movement and stride reset");

var replayGame = new GameSession(strolling, 29);
var commands = Enumerable.Range(0,90).Select(i => new InputCommand(Buttons.Forward | (i==23 ? Buttons.Fire : 0),0,0)).ToArray();
var tape = ReplayTape.Record(replayGame, commands);
using var stream = new MemoryStream();
tape.Save(stream);
stream.Position = 0;
var verified = ReplayTape.Read(stream).Verify(strolling);
Check(verified.Snapshot.Tick == 90 && verified.Snapshot.Sounds.SequenceEqual(replayGame.Snapshot.Sounds),
    "Per-tick replay digest covers transient audio, traces and gait state");
Console.WriteLine($"PASS recording, serializing and replaying {tape.Frames.Length} event-bearing ticks");
