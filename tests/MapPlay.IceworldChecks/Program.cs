using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.MapPlay;
using LineCs.Navigation;

if (args.Length!=1) { Console.Error.WriteLine("MapPlay.IceworldChecks <classic fy_iceworld.bsp>"); return 2; }
var selected=SelectedMaps.Load(args[0],SelectedMaps.Iceworld).Definition;
var world=selected.Scene.Collision;
var slots=selected.Spawns;
void Check(bool condition,string message) { if (!condition) throw new InvalidDataException(message); }
Check(slots.Count(s=>s.Team==Team.T)==5 && slots.Count(s=>s.Team==Team.CT)==5, "Expected 5v5.");
var up=Vector3.UnitZ;
var positions=new List<object>();
int sightRays=0;
float closestPair=float.PositiveInfinity;
var targets=new HashSet<int>();
foreach (var slot in slots)
{
    var forward=new Vector3(MathF.Cos(slot.Yaw),MathF.Sin(slot.Yaw),0);
    var support=world.TraceHull(slot.Center,slot.Center-2*up,Stance.Stand);
    Check(!support.StartSolid && !support.AllSolid && support.Fraction<1 && support.Normal.Z>=CharacterShapeProfile.GoldSrc.WalkableNormalZ,
        "Unsupported or obstructed starting hull.");
    float minAngle=180;
    foreach (var other in slots.Where(s=>s!=slot))
    {
        closestPair=MathF.Min(closestPair,Vector3.Distance(slot.Center,other.Center));
        if (slot.Team==other.Team) continue;
        var direction=Vector3.Normalize(other.Center-slot.Center);
        minAngle=MathF.Min(minAngle,MathF.Acos(Math.Clamp(Vector3.Dot(forward,direction),-1,1))*180/MathF.PI);
        foreach (int x in new[]{-16,0,16})
        foreach (int y in new[]{-16,0,16})
        foreach (int z in new[]{-35,-16,0,18,22,35})
        {
            var ray=world.TraceRay(slot.Center+22*up,other.Center+new Vector3(x,y,z));
            Check(!ray.StartSolid && !ray.AllSolid && ray.Fraction<1, "Uncovered opposing spawn or invalid eye.");
            sightRays++;
        }
    }
    Check(minAngle>30,"Spawn faces an opposing slot within 30 degrees.");
    var visibleGear=selected.Pickups.Select(p=>(Item:p,Delta:new Vector3(p.Center.X-slot.Center.X,p.Center.Y-slot.Center.Y,0)))
        .Where(p=>Vector3.Dot(forward,Vector3.Normalize(p.Delta))>.99999f)
        .OrderBy(p=>p.Delta.LengthSquared()).First();
    var target=slot.Center+visibleGear.Delta;
    var sight=world.TraceRay(slot.Center+22*up,visibleGear.Item.Center);
    var clear=world.TraceHull(slot.Center,target+forward*16,Stance.Stand);
    Check(!sight.StartSolid && sight.Fraction==1 && !clear.StartSolid && clear.Fraction==1 &&
        NavRoutes.CanWalk(world,slot.Center,target,Stance.Stand),"Gun cannot be seen/reached on the initial heading.");
    Check(visibleGear.Delta.Length()<=300 && targets.Add(visibleGear.Item.Id),"Overlong or shared initial equipment heading.");
    positions.Add(new {team=slot.Team.ToString(),slot.Center,yawDegrees=slot.Yaw*180/MathF.PI,
        armoury=visibleGear.Item.Id,walkToWeapon=visibleGear.Delta.Length(),minEnemyBearingDegrees=minAngle});
}
Check(closestPair>2*CharacterShapeProfile.GoldSrc.Radius,"Overlapping spawn hulls.");

var runs=new List<object>();
var replays=new List<object>();
foreach (var (seed,forwardInput) in new[]{(1UL,false),(22UL,true)})
{
    var game=new GameSession(selected,seed);
    var inputs=new List<InputCommand>();
    for (int round=1;round<=2;round++)
    {
        long start=game.Snapshot.Tick;
        Check(game.Snapshot.Actors.Select(a=>(a.Team,a.Center,a.Yaw,a.Health)).SequenceEqual(
            slots.Select(s=>(s.Team,s.Center,s.Yaw,100))) &&
            game.Snapshot.Ammo==0 && game.Snapshot.Items.Length==selected.Pickups.Length, "Round did not restore the covered roster and ground equipment.");
        var pickupTicks=new Dictionary<int,long>();
        long? firstShot=null,firstDamage=null;
        int eliminations=0;
        string? winner=null;
        while(game.Snapshot.Round==round && game.Snapshot.Tick-start<=selected.Rules.RoundTicks+selected.Rules.IntermissionTicks)
        {
            long age=game.Snapshot.Tick-start;
            var input=new InputCommand(forwardInput && age<40 ? Buttons.Forward : Buttons.None,0,0);
            inputs.Add(input);
            game.Step(input);
            long elapsed=game.Snapshot.Tick-start;
            foreach (var e in game.LastEvents)
            {
                if(e.Kind=="pickup") pickupTicks.TryAdd(e.ActorId,elapsed);
                if(e.Kind=="shot") firstShot??=elapsed;
                if(e.Kind is "damaged" or "eliminated") firstDamage??=elapsed;
                if(e.Kind=="eliminated") eliminations++;
            }
            if (game.Snapshot.Outcome.Length>0) winner=game.Snapshot.Outcome;
        }
        Check(game.Snapshot.Round==round+1 && winner is "T" or "CT" && eliminations>0 && firstShot>0,
            $"Round failed to reach a combat result: seed {seed} round {round} outcome {winner}.");
        Check(Enumerable.Range(1,9).All(id=>pickupTicks.ContainsKey(id)),"An opening bot never found a weapon.");
        if(forwardInput) Check(pickupTicks.GetValueOrDefault(0) is >0 and <=40,"Walking straight did not collect local equipment.");
        Check(firstDamage>pickupTicks.Values.Max(),"An actor took damage before opening pickups finished.");
        runs.Add(new {seed,input=forwardInput ? "forward first 40 ticks" : "idle",round,winner,restartTick=game.Snapshot.Tick,
            pickupTicks,firstShot,firstDamage,eliminations});
    }
    var tape=ReplayTape.Record(new GameSession(selected,seed),inputs);
    var replay=tape.Verify(selected);
    Check(replay.Snapshot.Round==3 && replay.Snapshot.Actors.SequenceEqual(game.Snapshot.Actors),
        "Replay did not reproduce the third-round starting roster.");
    replays.Add(new {seed,tape.FinalTick,tape.MatchSha256,tape.FinalStateSha256});
}
Console.WriteLine(JsonSerializer.Serialize(new {scope="headless, locked classic fy_iceworld, no Rhino",passed=true,
    runtime=RuntimeInformation.FrameworkDescription, selected.Scene.Identity, collisionSha256=((ICollisionIdentity)world).CollisionSha256,
    selected.RulesId,opposingDirectedPairs=50,blockedBodySampleRays=sightRays,closestPair,positions,runs,replays},
    new JsonSerializerOptions {WriteIndented=true,IncludeFields=true}));
return 0;
