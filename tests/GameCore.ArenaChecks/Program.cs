using System.Numerics;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.Movement;

static void Assert(bool v, string msg) { if (!v) throw new Exception(msg); }
var game = TrainingArena.Create(22);
Assert(game.Snapshot.Actors.Length == 10 && game.Snapshot.Actors.Count(a => a.Team == Team.T) == 5
    && game.Snapshot.Items.Length == 10 && game.Snapshot.Ammo == 0, "initial teams and pickups");
var original = game.Snapshot;
for (int i = 0; i < 10; i++) game.Step(new InputCommand(Buttons.Forward, 0, 0));
Assert(game.Snapshot.Ammo == 20 && game.Snapshot.Items.Length < 10 && original.Items.Length == 10, "pickup as player enters radius");
var crouched = game.Step(new InputCommand(Buttons.Crouch, 0, 0)).Actors[0];
Assert(crouched.Posture == Stance.Crouch && crouched.Center.Z < original.Actors[0].Center.Z, "crouched volume");
Console.WriteLine("PASS synthetic ten-actor spawn, ground pickup and posture");

static MatchDefinition Duel(bool wall, int roundTicks = 100)
{
    List<SolidBox> boxes = [new(new(-200,-200,-40),new(200,200,0))];
    if (wall) boxes.Add(new(new(-8,-64,0),new(8,64,100)));
    var s = new SceneGeometry(new("arena-check", "generated", wall ? "wall" : "open", null,null),
        [], [], new BoxWorld(boxes), new([],[]));
    return new(s, "duel-check", [new(Team.T,new(-80,0,36),0), new(Team.CT,new(80,0,36),MathF.PI)],
        [new(44,new(-80,0,4),"carbine")], RuleProfile: new(RoundTicks: roundTicks, IntermissionTicks: 3));
}
var duel = new GameSession(Duel(false), 4);
var fire = new InputCommand(Buttons.Fire, 0, 0);
var bodyShot = fire with { PitchDelta = -0.09f };
duel.Step(bodyShot);
for (int i = 1; i < 21; i++) duel.Step(fire);
Assert(duel.Snapshot.Phase == "round-over" && duel.Snapshot.Outcome == "T" && duel.Snapshot.Ammo == 17
    && duel.Snapshot.Actors[1].Health == 0, "pickup, three shots, elimination");
for (int i = 0; i < 3; i++) duel.Step(fire);
Assert(duel.Snapshot.Round == 2 && duel.Snapshot.Phase == "live" && duel.Snapshot.Ammo == 0
    && duel.Snapshot.Items.Length == 1 && duel.Snapshot.Actors.All(a => a.Health == 100), "fresh round");
Console.WriteLine("PASS pickup, damage, team result and automatic clean restart");

var blocked = new GameSession(Duel(true, 26), 4);
for (int i = 0; i < 26; i++) blocked.Step(fire);
Assert(blocked.Snapshot.Actors[1].Health == 100 && blocked.Snapshot.Outcome == "draw", "wall occlusion and timeout");
Console.WriteLine("PASS solid cover stops shots; unresolved time limit draws");
var replay = ReplayTape.Record(new GameSession(Duel(false), 4), Enumerable.Range(0, 29).Select(i => i is 0 or 24 ? bodyShot : fire));
Assert(replay.Verify(Duel(false)).Snapshot.Round == 2, "full-round replay");
Console.WriteLine("PASS full-round replay includes cooldown, inventory and movement state");
