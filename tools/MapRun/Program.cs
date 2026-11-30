using System.Diagnostics;
using System.Text.Json;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.MapPlay;

if(args.Length!=2){ Console.Error.WriteLine("MapRun <fy_iceworld|de_dust2> <local bsp>");return 2; }
var timer=Stopwatch.StartNew();
var game=SelectedMaps.Load(args[1],args[0],22);
var buildMs=timer.ElapsedMilliseconds;
var counts=new SortedDictionary<string,int>();
string? winner=null;
int roundEnd=0;
string? objectiveResult=null;
timer.Restart();
for(int i=1;i<=7800;i++)
{

    game.Step(new(i<=40 ? Buttons.Forward|Buttons.Fire : Buttons.Fire,0,0));
    foreach(var e in game.LastEvents) counts[e.Kind]=counts.GetValueOrDefault(e.Kind)+1;
    if(game.Snapshot.Outcome.Length>0 && winner==null){winner=game.Snapshot.Outcome;roundEnd=i;objectiveResult=game.ObjectiveState?.Result.ToString();}
    if(game.Snapshot.Round>=2)break;
}
var scene=game.Definition.Scene;
Console.WriteLine(JsonSerializer.Serialize(new{category="headless-real-map",seed=game.Seed,scene.Identity,compileMs=buildMs,
    runMs=timer.ElapsedMilliseconds,actors=game.Snapshot.Actors.Length,items=game.Definition.Pickups.Length,
    nodes=scene.Navigation.Nodes.Length,verifiedLinks=scene.Navigation.Links.Count(l=>l.TraversalVerified),counts,winner,objectiveResult,roundEnd,
    tick=game.Snapshot.Tick,round=game.Snapshot.Round}, new JsonSerializerOptions{WriteIndented=true}));
return game.Snapshot.Round>=2 && counts.GetValueOrDefault("shot")>0 ? 0:1;
