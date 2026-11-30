using System.Numerics;
using System.Security.Cryptography;
using LineCs.Contracts;
using LineCs.MapCompiler;
using LineCs.Movement;

int checks = 0;
void Check(bool pass, string name)
{
    if (!pass) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
    checks++;
}
static bool Near(float a, float b) => Math.Abs(a-b) < .0001;
static GoldSrcMap Compile(byte[] b) => GoldSrcMap.Compile(b, "layered-quads", "synthetic", "fixture-v1");
static int Lump(byte[] b, int lump) => BitConverter.ToInt32(b, 4 + lump*8);
void Reject(Action body, string message)
{
    try { body(); } catch (InvalidDataException) { Check(true, message); return; }
    throw new Exception(message);
}
byte[] fixture = Fixture.Create();
var map = Compile(fixture);
var scene = map.Geometry;
Check(scene.Identity.Bytes == fixture.Length && scene.Identity.Sha256 == Convert.ToHexString(SHA256.HashData(fixture)).ToLowerInvariant(), "raw bytes and SHA-256");
Check(scene.VisibleEdges.Length == 10 && scene.DepthMesh.Length == 6, "3 quads, perimeter only and 6 depth triangles");
Check(scene.DepthMesh.All(t => Vector3.Cross(t.B-t.A, t.C-t.A).Z > 0), "consistent depth winding with negative surfedges");
Check(!scene.VisibleEdges.Any(e => e.A == new Vector3(64,0,0) && e.B == new Vector3(64,64,0)), "coplanar seam eliminated across duplicated vertices");
Check(map.Entities.Length == 3 && map.TriggerVolumes.Length == 1 && map.DeferredBrushModels.Length == 0, "brush trigger and spawn are distinct");
Check(map.InsideTrigger(0,new(32,32,60)) && !map.InsideTrigger(0,new(0,0,60)), "translated trigger checks its actual hull");
var collision = scene.Collision;
float skin = CharacterShapeProfile.GoldSrc.Skin;
var fingerprint = ((ICollisionIdentity)collision).CollisionSha256;
Check(fingerprint.Length == 64 && fingerprint != scene.Identity.Sha256 &&
    fingerprint == ((ICollisionIdentity)Compile(fixture).Geometry.Collision).CollisionSha256,
    "collision provenance binds BSP and backend version");
Check(collision.TraceRay(new(-60,32,60),new(70,32,60)) == Trace.Clear, "trigger does not block sight");
Check(collision.TraceHull(new(-60,32,60),new(70,32,60),Stance.Stand) == Trace.Clear, "trigger does not obstruct walking");
Vector3 start = new(0,0,72), target = Vector3.Zero;
Check(Near(collision.TraceHull(start,target,Stance.Stand).Fraction,(36-skin)/72), "pre-expanded standing hull stops at Z=36 plus skin");
Check(Near(collision.TraceHull(start,target,Stance.Crouch).Fraction,(54-skin)/72), "pre-expanded crouch hull stops at Z=18 plus skin");
Check(Near(collision.TraceRay(start,new(0,0,-72)).Fraction,.5f), "point hull hits geometry at Z=0");
var overhead = collision.TraceHull(start,new(0,0,200),Stance.Stand);
Check(Near(overhead.Fraction,(12f-skin)/128) && overhead.Normal == -Vector3.UnitZ, "3D overhead collision and entering normal");
Check(collision.TraceHull(new(0,0,36),new(0,0,20),Stance.Stand) is {StartSolid:false, Fraction:0}, "move into touching floor");
Check(collision.TraceHull(new(0,0,35),new(0,0,60),Stance.Stand) is {StartSolid:true,AllSolid:false}, "escape solid interval");
Check(collision.TraceHull(new(0,0,35),new(0,0,25),Stance.Stand) is {StartSolid:true,AllSolid:true}, "fully solid sweep");
Check(scene.Navigation.Nodes.Length == 3 && scene.Navigation.Links.Length == 2 &&
      scene.Navigation.Links.All(l => !l.TraversalVerified), "candidate navigation separates overlapping floors");
var sampled = Compile(Fixture.Create(surfaceScale:4)).Geometry.Navigation;
Check(sampled.Nodes.Length > 20 && sampled.Nodes.Any(n=>n.Center.X == 80 && n.Center.Y == 80 && n.Center.Z < 80)
    && sampled.Nodes.Any(n=>n.Center.X == 80 && n.Center.Y == 80 && n.Center.Z > 150) &&
    sampled.Links.All(l=>!l.TraversalVerified), "walkable interiors sampled on both stacked layers before verification");
var wall = Compile(Fixture.Create("func_wall"));
Check(wall.Geometry.VisibleEdges.Length == 14 && wall.TriggerVolumes.Length == 0 &&
      Near(wall.Geometry.Collision.TraceRay(new(0,32,60),new(100,32,60)).Fraction,.22f), "translated static brush occludes and collides");
Check(fingerprint != ((ICollisionIdentity)wall.Geometry.Collision).CollisionSha256, "different brush collision digest");
Trace endpoint = wall.Geometry.Collision.TraceHull(new(0,32,36),new(6,32,36),Stance.Stand);
Check(endpoint.Fraction < 1 && endpoint.Normal == -Vector3.UnitX, "front-solid contact exactly at endpoint");
var visual = Compile(Fixture.Create("func_illusionary"));
Check(visual.VisualOnlyBrushes.Length == 1 && visual.Geometry.VisibleEdges.Length == 14 &&
    visual.Geometry.Navigation.Nodes.Length == 3 && visual.Geometry.Collision.TraceRay(new(0,32,60),new(100,32,60)) == Trace.Clear,
    "illusionary brush rendered with no collision or phantom waypoint");
string breakFields = "\"targetname\" \"crateA\" \"spawnflags\" \"1\"";
string site = "{\"classname\" \"func_bomb_target\" \"target\" \"crateA\"}";
var crate = Compile(Fixture.Create("func_breakable",breakFields,site));
Check(crate.RoundEndBreakables.Length == 1 && crate.Geometry.VisibleEdges.Length == 14 &&
    Near(crate.Geometry.Collision.TraceRay(new(0,32,60),new(100,32,60)).Fraction,.22f), "round-ending site crate is solid during live play");
var ordinaryCrate = Compile(Fixture.Create("func_breakable",breakFields));
Check(ordinaryCrate.RoundEndBreakables.IsEmpty && ordinaryCrate.DeferredBrushModels.Length==1,
    "breakable without matching site target deferred");
var shared = Compile(Fixture.Create("func_breakable",breakFields,site+"{\"classname\" \"trigger_once\" \"target\" \"crateA\"}"));
Check(shared.DeferredBrushModels.Length==1,"midround target excludes static crate");
var actor = new CharacterState(new(-30,32,36), Vector3.Zero, Stance.Stand, true);
for (int i=0;i<24;i++) actor = CharacterController.Step(wall.Geometry.Collision,actor,new(180,0),false,false);
Vector3 contact = actor.Center;
Console.WriteLine($"wall contact={contact} solid={wall.Geometry.Collision.TraceHull(contact,contact,Stance.Stand).StartSolid}");
for (int i=0;i<6;i++) actor = CharacterController.Step(wall.Geometry.Collision,actor,new(0,180),false,false);
for (int i=0;i<6;i++) actor = CharacterController.Step(wall.Geometry.Collision,actor,new(-180,0),false,false);
Check(MathF.Abs(contact.X - 6) < .04f && !wall.Geometry.Collision.TraceHull(contact,contact,Stance.Stand).StartSolid
    && actor.Center.Y > 45 && actor.Center.X < -8 && actor.Grounded, "real controller slides and backs away after BSP front-solid wall contact");
var door = Compile(Fixture.Create("func_door_rotating"));
Check(door.DeferredBrushModels.Length == 1 && door.Geometry.VisibleEdges.Length == 10, "unsupported movable brush reported");
Reject(() => GoldSrcMap.Compile(fixture, "layered-quads", "synthetic","fixture-v1",new string('0',64)), "different variant fingerprint refused");
Reject(() => Compile(fixture[..123]), "short header refused");
byte[] Patch(int at, byte[] value) { var data = (byte[])fixture.Clone(); value.CopyTo(data, at); return data; }
Reject(() => Compile(Patch(0, BitConverter.GetBytes(29))), "BSP variant refused");
Reject(() => Compile(Patch(4+7*8,BitConverter.GetBytes(int.MaxValue))), "invalid lump extent refused");
Reject(() => Compile(Patch(Lump(fixture,13),BitConverter.GetBytes(int.MinValue))), "invalid signed edge refused");
Reject(() => Compile(Patch(Lump(fixture,5)+4,BitConverter.GetBytes((short)0))), "cyclic point tree refused");
string path = Path.Combine(Path.GetTempPath(), $"line-cs-{Guid.NewGuid():N}.bsp");
try
{
    File.WriteAllBytes(path,fixture);
    var loaded = GoldSrcMap.Load(path, "authored-fixture", "v1", scene.Identity.Sha256);
    Check(loaded.Geometry.Identity.Source=="authored-fixture" && loaded.Geometry.Identity.Version=="v1"
        && loaded.Geometry.Identity.Name == Path.GetFileNameWithoutExtension(path)
        && fixture.SequenceEqual(File.ReadAllBytes(path)), "read-only path import with pinned provenance");
}
finally { File.Delete(path); }
Console.WriteLine($"PASS {checks} checks; synthetic fixture {scene.Identity.Bytes} bytes SHA-256 {scene.Identity.Sha256}");
