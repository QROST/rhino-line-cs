using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using LineCs.Contracts;
using LineCs.MapCompiler;
using LineCs.Movement;
using LineCs.Navigation;

// Exercise the selected, locally supplied map; metrics retain failed and disconnected links.
if (args.Length != 4)
{
    Console.Error.WriteLine("Usage: MapCompilerFieldCheck map.bsp source version expected-sha256");
    return 2;
}
var clock=Stopwatch.StartNew();
var map = GoldSrcMap.Load(args[0],args[1],args[2],args[3]);
var scene = map.Geometry;
long compileMs=clock.ElapsedMilliseconds;
var nav = NavRoutes.Verify(scene.Collision,scene.Navigation);
long verifyMs=clock.ElapsedMilliseconds-compileMs;
var planner = new RoutePlanner(nav);
var attached = new List<(string Team, int Node, CharacterState Spawn)>();
int blockedSpawns = 0, groundedSpawns = 0, unattachedSpawns = 0;
foreach (var e in map.Entities.Where(e => e.ClassName is "info_player_start" or "info_player_deathmatch"))
{
    if (scene.Collision.TraceHull(e.Origin,e.Origin,Stance.Stand).StartSolid) { blockedSpawns++; continue; }
    var actor = new CharacterState(e.Origin,Vector3.Zero,Stance.Stand,false);
    for (int tick=0;tick<180 && !actor.Grounded;tick++)
        actor = CharacterController.Step(scene.Collision,actor,Vector2.Zero,false,false);
    if (!actor.Grounded) continue;
    groundedSpawns++;
    var nearest = nav.Nodes.OrderBy(n=>Vector3.DistanceSquared(n.Center,actor.Center)).Take(8);
    bool ok = false;
    foreach (var node in nearest)
    {
        if (!NavRoutes.CanWalk(scene.Collision,actor.Center,node.Center,Stance.Stand) ||
            !NavRoutes.CanWalk(scene.Collision,node.Center,actor.Center,Stance.Stand)) continue;
        attached.Add((e.ClassName == "info_player_start" ? "CT" : "T", node.Id, actor));
        ok = true;
        break;
    }
    if (!ok) unattachedSpawns++;
}
int connected = 0, pairs = 0;
foreach (var t in attached.Where(a=>a.Team=="T"))
foreach (var ct in attached.Where(a=>a.Team=="CT"))
{
    pairs++;
    if (planner.Find(t.Node,ct.Node).Length>0 && planner.Find(ct.Node,t.Node).Length>0) connected++;
}
var walks = new MapRouteChecks(map,nav,planner);
var sites = walks.Sites(attached);
var stacked = attached.Count>0 ? walks.CheckStack(attached[0].Node) : null;
var passed = pairs>0 && connected==pairs && blockedSpawns==0 && unattachedSpawns==0 &&
    groundedSpawns==map.Entities.Count(e=>e.ClassName is "info_player_start" or "info_player_deathmatch") &&
    sites.All(s=>s.AllSpawnsReachAndReturn && s.Routes.All(r=>r.Arrived)) &&
    (stacked is null || (stacked.Up.Arrived && stacked.Back.Arrived));
var drops = map.Entities.Where(e=>e.ClassName=="armoury_entity").Select(e=>
{
    var target = e.Origin - Vector3.UnitZ*512;
    var tr = scene.Collision.TraceRay(e.Origin,target);
    return new { tr.StartSolid, tr.Fraction, Distance=tr.Fraction*512 };
}).ToArray();
Console.WriteLine(JsonSerializer.Serialize(new
{
    passed, mapSha256=scene.Identity.Sha256,
    mapCompileMs=compileMs, controllerValidationMs=verifyMs, totalMs=clock.ElapsedMilliseconds,
    sites, stacked,
    collisionSha256=((ICollisionIdentity)scene.Collision).CollisionSha256,
    visibleEdges=scene.VisibleEdges.Length, depthTriangles=scene.DepthMesh.Length, waypoints=nav.Nodes.Length,
    candidateDirectedLinks=nav.Links.Length, verifiedDirectedLinks=nav.Links.Count(l=>l.TraversalVerified),
    blockedSpawns, groundedSpawns, unattachedSpawns, attachedSpawns=attached.Count,
    attachedOpposingSpawnPairs=pairs, mutuallyReachableOpposingSpawnPairs=connected,
    armouryCount=drops.Length,
    armouriesWithFloorBelow=drops.Count(d=>!d.StartSolid && d.Fraction<1),
    minArmouryPointToSurfaceDistance=drops.Length==0 ? (float?)null : drops.Min(d=>d.Distance),
    maxArmouryPointToSurfaceDistance=drops.Length==0 ? (float?)null : drops.Max(d=>d.Distance),
    triggerVolumes=map.TriggerVolumes.Length, deferredBrushes=map.DeferredBrushModels.Length,
    visualOnlyBrushes=map.VisualOnlyBrushes.Length, roundEndBreakables=map.RoundEndBreakables.Length
},new JsonSerializerOptions { WriteIndented=true }));
return passed ? 0 : 1;
