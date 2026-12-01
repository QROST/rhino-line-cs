using System.Numerics;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.Movement;
using LineCs.Navigation;
using LineCs.Objective;

static void Check(bool v, string msg) { if (!v) throw new Exception(msg); }
static InputCommand Demo(int i) => new((i < 12 ? Buttons.Forward : Buttons.None) | Buttons.Fire, 0, i == 0 ? -0.02f : 0);
var game = TrainingArena.Create(22);
var armed = new HashSet<int>();
var shooters = new HashSet<int>();
int eliminations = 0;
while (game.Snapshot.Phase == "live" && game.Snapshot.Tick < 1800)
{
    game.Step(Demo((int)game.Snapshot.Tick));
    foreach (var e in game.LastEvents)
    {
        if (e.Kind == "pickup") armed.Add(e.ActorId);
        if (e.Kind == "shot") shooters.Add(e.ActorId);
        if (e.Kind == "eliminated") eliminations++;
    }
}
Check(armed.Count == 10 && shooters.Contains(0) && shooters.Count >= 7 && eliminations >= 5, $"player and bots engage: armed {armed.Count}, shooters {shooters.Count}, eliminated {eliminations}");
Check(game.Snapshot.Outcome is "T" or "CT", "team wins before ordinary timeout");
int endTick = (int)game.Snapshot.Tick;
Console.WriteLine($"PASS Grid Yard seed 22: {armed.Count} collected, {shooters.Count} fired, {eliminations} eliminated, {game.Snapshot.Outcome} at tick {endTick}");
while (game.Snapshot.Round == 1) game.Step(default);
Check(game.Snapshot.Items.Length == 10 && game.Snapshot.Actors.All(a => a.Health == 100), "restart");
var recorded = ReplayTape.Record(TrainingArena.Create(22), Enumerable.Range(0, endTick + 150).Select(Demo));
Check(recorded.Verify(TrainingArena.CreateDefinition()).Snapshot.Round == 2, "bots replay through restart");
Console.WriteLine($"PASS complete 1+9 input replay and restart: {recorded.FinalStateSha256}");

var floor = new SolidBox(new(-256,-192,-40),new(256,192,0));
var cover = new SolidBox(new(-12,-52,0),new(12,52,96));
var covered = new BoxWorld([floor,cover]);
var candidate = new NavGraph([new(1,new(-96,0,36)), new(2,new(-96,96,36)), new(3,new(96,96,36)), new(4,new(96,0,36))],
    [new(1,2,Stance.Stand,false),new(2,3,Stance.Stand,false),new(3,4,Stance.Stand,false)]);
MatchDefinition BotFixture(ICollision world, NavGraph g) => new(new(new("waypoint-check","generated","test-v1",null,null),
    [],[],world,g), "path-check", [new(Team.T,new(180,-120,36),0), new(Team.CT,new(-96,0,36),0)],
    [new(1,new(96,0,4),"carbine")]);
var detour = new GameSession(BotFixture(covered,NavRoutes.Verify(covered,candidate)),7);
bool route = false, pickup = false;
float y = 0;
for (int i = 0; i < 180 && !pickup; i++)
{
    detour.Step(default);
    y = MathF.Max(y, detour.Snapshot.Actors[1].Center.Y);
    route |= detour.LastEvents.Any(e => e.ActorId == 1 && e.Kind == "bot-route");
    pickup |= detour.LastEvents.Any(e => e.ActorId == 1 && e.Kind == "pickup");
}
Check(route && pickup && y > 68, "verified detour to occluded pickup");
Console.WriteLine("PASS occluded pickup reached along verified waypoints");

var gate = new SwitchWorld(new BoxWorld([floor]), new BoxWorld([floor,new(new(-48,-192,0),new(-40,192,96))]));
var stuck = new GameSession(BotFixture(gate,new([],[])), 7);
bool recovered = false;
pickup = false;
for (int i = 0; i < 200 && !pickup; i++)
{
    gate.Blocked = i is >= 3 and < 55;
    stuck.Step(default);
    recovered |= stuck.LastEvents.Any(e => e.Kind == "bot-recover");
    pickup |= stuck.LastEvents.Any(e => e.ActorId == 1 && e.Kind == "pickup");
}
Check(recovered && pickup, "recover and replan after blocked route opens");
Console.WriteLine("PASS stalled actor recovers, replans and reaches item");
// A narrow authored interaction region exposes navigation that stops several units short.
var exactWorld = new BoxWorld([floor]);
var exactSites = new[] { new SiteTarget("A",new(1.37f,0,36)), new SiteTarget("B",new(10.25f,80,36)) };
string? AtExact(Vector3 point)
{
    foreach (var s in exactSites) if (Vector3.DistanceSquared(point,s.Center) < 0.02f) return s.Name;
    return null;
}
var exactMap = BotFixture(exactWorld,new([],[])) with
{
    Spawns = [new(Team.CT,new(198,104,36),0), new(Team.T,new(-96,0,36),0)],
    Pickups = [], Demolition = new DemolitionSetup(new string('A',64),[.. exactSites],AtExact,new ObjectiveProfile(200,2,90,30,20,24,36),1)
};
var exactGame = new GameSession(exactMap,0);
for (int i=0; i<80 && exactGame.ObjectiveState!.Phase==DevicePhase.Carried; i++) exactGame.Step(default);
Check(exactGame.ObjectiveState is { Phase:DevicePhase.Planted, Site:"A" }
    && Vector3.Distance(exactGame.Snapshot.Actors[1].Center,exactSites[0].Center) <= 0.1f,
    "the bot must take the final fractional step");
Console.WriteLine("PASS precise waypoint arrival permits interaction inside a narrow volume");

sealed class SwitchWorld(ICollision open, ICollision shut) : ICollision
{
    public bool Blocked { get; set; }
    private ICollision Current => Blocked ? shut : open;
    public Trace TraceRay(Vector3 a, Vector3 b) => Current.TraceRay(a,b);
    public Trace TraceHull(Vector3 a, Vector3 b, Stance p) => Current.TraceHull(a,b,p);
}
