using System.Numerics;
using LineCs.Contracts;
using LineCs.Movement;

var ground = new SolidBox(new(-500,-500,-100), new(500,500,0));
CharacterState Walk(ICollision world, int ticks, Vector2 speed, CharacterState? start = null)
{
    var state = start ?? new CharacterState(new(0,0,36), Vector3.Zero, Stance.Stand, true);
    for (int i=0; i<ticks; i++) state = CharacterController.Step(world,state,speed,false,false);
    return state;
}
void Check(string name, bool value)
{
    if (!value) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}
var wall = new BoxWorld([ground, new(new(50,-200,0),new(51,200,150))]);
var slide = Walk(wall,30,new(200,100));
Check("body sweep and tangential sliding", Math.Abs(slide.Center.X-34)<0.01 && slide.Center.Y>48 && slide.Grounded);
Check("thin wall blocks fast actor", Walk(wall,1,new(12000,0)).Center.X<=34.01f);
Check("ray and body use separate extents", wall.TraceRay(new(0,0,36),new(100,0,36)).Fraction==0.5f);
foreach(var height in new[]{17,18,19})
{
    var world = new BoxWorld([ground,new(new(50,-100,0),new(180,100,height))]);
    var state = Walk(world,40,new(180,0));
    Check($"step {height}", height<=18 ? state.Center.X>100 && Math.Abs(state.Center.Z-36-height)<0.01 : state.Center.X<=34.01f);
}
var levels = new BoxWorld([ground,new(new(-100,-100,52),new(100,100,60))]);
var crouched = new CharacterState(new(0,0,18), Vector3.Zero, Stance.Crouch,true);
Check("low ceiling blocks stand", CharacterController.Step(levels,crouched,Vector2.Zero,false,false).Posture==Stance.Crouch);
Check("upper stacked level", Walk(levels,5,new(50,0),new(new(0,0,96),Vector3.Zero,Stance.Stand,true)).Center.Z==96);
var flat = new BoxWorld([ground]);
var jumper = CharacterController.Step(flat,Walk(flat,1,Vector2.Zero),Vector2.Zero,true,false);
Check("jump and land", !jumper.Grounded && jumper.Center.Z>36 && Walk(flat,90,Vector2.Zero,jumper).Grounded);
var slope = Walk(new Slope(.5f),30,new(120,0));
Check("walkable slope", slope.Grounded && Math.Abs(slope.Center.Z-66)<0.05f);
var steep = Walk(new Slope(2),30,new(120,0));
Check("steep slope blocks ascent",steep.Center.X<1);
sealed class Slope(float grade) : ICollision
{
    public Trace TraceRay(Vector3 a,Vector3 b)=>Plane(a,b,0);
    public Trace TraceHull(Vector3 a,Vector3 b,Stance stance)=>Plane(a,b,CharacterShapeProfile.GoldSrc.HalfHeight(stance));
    private Trace Plane(Vector3 a,Vector3 b,float height)
    {
        float from=a.Z-a.X*grade-height, to=b.Z-b.X*grade-height;
        if(from < -0.001f) return new(0,Vector3.Zero,true,to<0);
        return to < -0.001f ? new(Math.Max(0,from/(from-to)),Vector3.Normalize(new(-grade,0,1)),false,false) : Trace.Clear;
    }
}
