using System.Numerics;
using LineCs.Contracts;
using LineCs.Navigation;
using LineCs.Movement;
var ground = new SolidBox(new(-128,-128,-50),new(128,128,0));
var lowPass = new SolidBox(new(10,-25,48),new(30,25,130));
var balcony = new SolidBox(new(40,-25,90),new(100,25,100));
var world = new BoxWorld([ground,lowPass,balcony]);
NavGraph graph = new([new(0,new(-30,0,36)),new(1,new(64,0,36)),new(2,new(64,0,136)),new(3,new(80,0,36))],
    [new(0,1,Stance.Stand,true),new(0,1,Stance.Crouch,false),new(1,2,Stance.Stand,true),new(1,3,Stance.Stand,false)]);
var verified=NavRoutes.Verify(world,graph);
void Check(string name,bool pass){if(!pass)throw new Exception(name);Console.WriteLine("PASS "+name);}
Check("candidate flags recomputed through standing and crouching controllers",
    verified.Links.Select(l=>l.TraversalVerified).SequenceEqual(new[]{false,true,false,true}));
var planner=new RoutePlanner(verified);
Check("verified directed A* route incl. tunnel",planner.Find(0,3).SequenceEqual(new[]{0,1,3}));
Check("same XY upper level unreachable",planner.Find(0,2).IsEmpty);
Check("reverse link requires separate traversal",planner.Find(3,0).IsEmpty);
Check("unknown node",planner.Find(0,5).IsEmpty);
var pit=new BoxWorld([new(new(-64,-32,-50),new(0,32,0)),new(new(100,-32,-50),new(160,32,0))]);
Check("gap rejected without support",!NavRoutes.CanWalk(pit,new(-35,0,36),new(135,0,36),Stance.Stand));
var wall = new BoxWorld([ground,new(new(26,-32,0),new(32,32,100))]);
Check("endpoint inside wall rejected despite arrival tolerance",!NavRoutes.CanWalk(wall,new(0,0,36),new(11,0,36),Stance.Stand));
