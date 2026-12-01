using System.Collections.Immutable;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.Movement;
using LineCs.Objective;

static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
static SpawnPoint Spawn(Team team, float x, float y = 0, float angle = 0) => new(team, new(x,y,36), angle);
static MatchDefinition Map(ImmutableArray<SpawnPoint> spawns, int carrier, ObjectiveProfile profile, float a = -96, float b = 96, bool wall = false)
{
    List<SolidBox> boxes = [new(new(-360,-180,-40),new(360,180,0))];
    if (wall) boxes.Add(new(new(-1,-180,0),new(1,180,96)));
    var scene = new SceneGeometry(new("objective-check", "procedural", "v1", null, null), [], [],
        new BoxWorld(boxes), new([],[]));
    ImmutableArray<SiteTarget> sites = [new("A",new(a,0,36)),new("B",new(b,0,36))];
    string? Contains(Vector3 p)
    {
        foreach (var site in sites)
            if (MathF.Abs(p.Z - site.Center.Z) <= 20 && Vector2.DistanceSquared(new(p.X,p.Y),new(site.Center.X,site.Center.Y)) <= 16 * 16)
                return site.Name;
        return null;
    }
    var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { a, b, radius = 16, halfHeight = 20 })));
    return new(scene, "demolition-check", spawns, [], RuleProfile: new(IntermissionTicks:3, ShotDamage:100,
        BotReactionTicks:3000, SpawnAmmo:3), Demolition:new(hash,sites,Contains,profile,carrier));
}

var use = new InputCommand(Buttons.Use,0,0);
var quick = new ObjectiveProfile(6,3,8,3,2,28,32);
var plant = new GameSession(Map([Spawn(Team.T,-96),Spawn(Team.CT,256)],0,quick), 1);
Check(plant.Snapshot.Ammo == 3 && plant.Snapshot.Items.Select(i=>i.Kind).SequenceEqual(["site-A","site-B","c4-carried"]), "round loadout and markers");
plant.Step(use);
Check(plant.ObjectiveState!.Progress == 1 && plant.Snapshot.ObjectiveHud.Contains("1/3"), "player starts use");
plant.Step(default);
Check(plant.ObjectiveState.Progress == 0, "release interrupts");
for (int i = 0; i < 3; i++) plant.Step(use);
Check(plant.ObjectiveState.Phase == DevicePhase.Planted && plant.ObjectiveState.Site == "A"
    && plant.Snapshot.Items.Any(i=>i.Kind=="c4-planted"), "legal plant on A");
for (int i = 0; i < 8; i++) plant.Step(default);
Check(plant.Snapshot.Outcome == "T" && plant.ObjectiveState.Result == RoundResult.Exploded, "fuse supersedes round time");
for (int i = 0; i < 3; i++) plant.Step(default);
Check(plant.Snapshot.Round == 2 && plant.Snapshot.Ammo == 3 && plant.ObjectiveState is
    { Phase:DevicePhase.Carried, Carrier:0, Progress:0, Tick:0, FuseDeadline:null, Result:RoundResult.Live }, "fresh objective");
Console.WriteLine("PASS player Use, interruption, site A, armed timer, explosion and new loadout");

var slow = new ObjectiveProfile(500,4,160,6,3,28,20);
var botMap = Map([Spawn(Team.T,-260,-100),Spawn(Team.T,-160),Spawn(Team.CT,256)],1,slow);
var bots = new GameSession(botMap,1);
long plantedAt = -1;
float ctTravelAfterPlant = 0;
Vector3 initialCt = default;
while (bots.Snapshot.Outcome == "" && bots.Snapshot.Tick < 500)
{
    bots.Step(default);
    if (bots.ObjectiveState is { Phase:DevicePhase.Planted, Site:"B" } && plantedAt < 0)
    {
        plantedAt = bots.Snapshot.Tick;
        initialCt = bots.Snapshot.Actors[2].Center;
    }
    if (plantedAt > 0)
        ctTravelAfterPlant = MathF.Max(ctTravelAfterPlant, Vector3.Distance(initialCt,bots.Snapshot.Actors[2].Center));
}
Check(plantedAt > 45 && ctTravelAfterPlant > 100 && bots.ObjectiveState!.Result == RoundResult.Defused && bots.Snapshot.Outcome == "CT",
    $"bot path and defuse: {plantedAt} {ctTravelAfterPlant} {bots.ObjectiveState}");
var tape = ReplayTape.Record(new GameSession(botMap,1), Enumerable.Repeat(default(InputCommand),(int)bots.Snapshot.Tick + 3));
Check(tape.Verify(botMap).Snapshot.Round == 2, "objective replay through restart");
try
{
    tape.Verify(botMap with { Demolition = botMap.Demolition! with { ZoneSha256 = new string('0',64) } });
    throw new Exception("Changed trigger binding accepted");
}
catch (InvalidDataException) {}
Console.WriteLine($"PASS bot walked to B, planted at tick {plantedAt}, CT travelled {ctTravelAfterPlant:0} units and defused at tick {bots.Snapshot.Tick}; replay {tape.FinalStateSha256}");

var dropped = new GameSession(Map([Spawn(Team.CT,-140),Spawn(Team.T,-40),Spawn(Team.T,140)],1,slow),0);
dropped.Step(new InputCommand(Buttons.Fire,0,0));
Check(dropped.ObjectiveState!.Phase == DevicePhase.Dropped && dropped.Snapshot.Items.Any(i=>i.Kind=="c4-dropped"), "death drops carrier's device");
for (int i = 0; i < 110 && dropped.ObjectiveState.Phase == DevicePhase.Dropped; i++) dropped.Step(default);
Check(dropped.ObjectiveState is { Phase:DevicePhase.Carried, Carrier:2 } && dropped.Snapshot.Actors[1].Health == 0, "surviving T physically recovered C4");
Console.WriteLine("PASS shot removes carrier, visible dropped C4 is collected by a moving teammate");

// A point ray can see the bottom of this four-unit seam, while the character
// hull remains supported by its lips. Routing must use the hull contact.
var seamMap = Map([Spawn(Team.CT,-140),Spawn(Team.T,-40),Spawn(Team.T,140)],1,slow,a:-40);
var seam = new BoxWorld([
    new(new(-360,-180,-40),new(-42,180,0)),
    new(new(-38,-180,-40),new(360,180,0)),
    new(new(-42,-180,-40),new(-38,180,-8))]);
var gapGame = new GameSession(seamMap with {Scene=seamMap.Scene with {Collision=seam}},0);
gapGame.Step(new InputCommand(Buttons.Fire,0,0));
Check(gapGame.ObjectiveState!.Phase == DevicePhase.Dropped &&
    gapGame.Snapshot.Items.Single(i=>i.Kind=="c4-dropped").Center.Z < 0, "dropped point marker projects inside seam");
for (int i=0; i<110 && gapGame.ObjectiveState.Phase==DevicePhase.Dropped; i++) gapGame.Step(default);
Check(gapGame.ObjectiveState is { Phase:DevicePhase.Carried, Carrier:2 } &&
    Vector3.Distance(gapGame.Snapshot.Actors[2].Center,seamMap.Spawns[2].Center)>100,
    "teammate could not physically approach and collect device over a narrow floor seam");
Console.WriteLine("PASS recovering bot crosses the seam despite its lower point marker");

var shield = new GameSession(Map([Spawn(Team.CT,18),Spawn(Team.T,-18)],1,quick with { UseRange=64 },a:-18,b:120,wall:true),0);
for (int i = 0; i < 14 && shield.Snapshot.Outcome == ""; i++) shield.Step(use);
Check(shield.Snapshot.Outcome == "T" && shield.ObjectiveState!.Result == RoundResult.Exploded, "nearby CT cannot defuse through a solid wall");
Console.WriteLine("PASS solid wall excludes a CT inside use radius");

var rescueMap = Map([Spawn(Team.CT,42,0,MathF.PI),Spawn(Team.T,-18)],1,slow with
    { RoundTicks=8, UseRange=80 },a:-18,b:120);
var rescue = new GameSession(rescueMap,0);
for (int i = 0; i < 4; i++) rescue.Step(default);
Check(rescue.ObjectiveState!.Phase == DevicePhase.Planted, "bot planted with last T alive");
rescue.Step(new InputCommand(Buttons.Fire | Buttons.Use,0,0));
Check(rescue.Snapshot.Phase == "live" && rescue.Snapshot.Actors[1].Health == 0, "planted round remains live when last T is removed");
for (int i = 0; i < 5; i++) rescue.Step(use);
Check(rescue.ObjectiveState.Result == RoundResult.Defused && rescue.Snapshot.Outcome == "CT", "CT finishes past normal deadline");
Console.WriteLine("PASS last T eliminated after plant; CT continues using and defuses past ordinary deadline");
var tie = new GameSession(rescueMap,0);
for (int i = 0; i < 3; i++) tie.Step(default);
tie.Step(new InputCommand(Buttons.Fire,0,0));
Check(tie.ObjectiveState!.Result == RoundResult.CTElimination && tie.ObjectiveState.FuseDeadline == null, "lethal game hit precedes plant completion on same tick");
Console.WriteLine("PASS same-tick lethal hit interrupts final plant step");


var rotating = new GameSession(Map([Spawn(Team.T,-80),Spawn(Team.CT,220),Spawn(Team.T,-60),Spawn(Team.T,-100)],2,
    slow with { RoundTicks=1 }),1);
foreach (var next in new[] { 2,3,0,2 })
{
    Check(rotating.ObjectiveState!.Carrier == next && rotating.Snapshot.ObjectiveHud.Contains($"#{next}"), "stable T carrier rotation");
    int oldRound = rotating.Snapshot.Round;
    while (rotating.Snapshot.Round == oldRound) rotating.Step(default);
}
Console.WriteLine("PASS round carrier rotates across T players in stable roster order");
