using LineCs.Contracts;
using System.Collections.Immutable;
using System.Numerics;

namespace LineCs.MapCompiler;

internal static class MapNavigation
{
    private const float Grid = 80, Reach = 192;
    private static readonly CharacterShapeProfile Shape = CharacterShapeProfile.GoldSrc;

    // Subdivide open floor interiors on one shared XY lattice. Each face contributes
    // its own native height so tunnels below decks remain separate graph layers.
    internal static void SampleFloor(List<Vector3> samples, Vector3[] face, Vector3 center, Vector3 normal)
    {
        if (face.Any(p=>MathF.Abs(p.X)>65536 || MathF.Abs(p.Y)>65536 || MathF.Abs(p.Z)>65536))
            throw new InvalidDataException("Floor exceeds supported GoldSrc coordinate range.");
        samples.Add(center);
        float xmin = face.Min(p=>p.X), xmax = face.Max(p=>p.X);
        float ymin = face.Min(p=>p.Y), ymax = face.Max(p=>p.Y);
        if ((xmax-xmin)*(ymax-ymin)<Grid*Grid) return;
        long scanCount=(long)(2+(xmax-xmin)/Grid)*(long)(2+(ymax-ymin)/Grid);
        if (scanCount+samples.Count>262144)
            throw new InvalidDataException("Navigation sampling exceeds the supported map budget.");
        // A convex BSP face can have either winding. Compare direction against its centroid.
        for (float x=MathF.Ceiling(xmin/Grid)*Grid; x<=xmax; x+=Grid)
        for (float y=MathF.Ceiling(ymin/Grid)*Grid; y<=ymax; y+=Grid)
        {
            bool inside = true;
            for (int i=0;i<face.Length;i++)
            {
                Vector3 a=face[i], b=face[(i+1)%face.Length];
                float at=(b.X-a.X)*(y-a.Y)-(b.Y-a.Y)*(x-a.X);
                float mid=(b.X-a.X)*(center.Y-a.Y)-(b.Y-a.Y)*(center.X-a.X);
                if (at*mid < -.001f) { inside=false; break; }
            }
            if (inside)
                samples.Add(new(x,y,center.Z-((x-center.X)*normal.X+(y-center.Y)*normal.Y)/normal.Z));
        }
    }

    private static Vector3? SupportedCenter(ICollision world, Vector3 floor, Stance posture)
    {
        var up = Vector3.UnitZ;
        var center = floor + up * Shape.HalfHeight(posture);
        // A swept box on a sloped plane rests above the center-line height.
        foreach (float rise in ProbeHeights)
        {
            var from = center + up*rise;
            var to = center - up*2;
            var tr = world.TraceHull(from,to,posture);
            if (!tr.StartSolid && !tr.AllSolid && tr.Fraction<1 && tr.Normal.Z>=Shape.WalkableNormalZ)
                return Vector3.Lerp(from,to,tr.Fraction) + up*(Shape.StandHalfHeight-Shape.HalfHeight(posture));
        }
        return null;
    }

    private static readonly float[] ProbeHeights = [.125f,8,16,24,32];
    private readonly record struct Sample(int Id, Vector3 Center, bool Stand);

    internal static NavGraph Build(List<Vector3> surfaces, ICollision world)
    {
        var nodes = ImmutableArray.CreateBuilder<NavNode>();
        var samples = new List<Sample>();
        var cells = new Dictionary<(int,int,int),List<Sample>>();
        var positions = new HashSet<(int,int,int)>();
        static (int,int,int) Cell(Vector3 v) => ((int)MathF.Floor(v.X/Reach),(int)MathF.Floor(v.Y/Reach),(int)MathF.Floor(v.Z/Reach));
        foreach (var p in surfaces)
        {
            var stand=SupportedCenter(world,p,Stance.Stand);
            var floorCenter=stand ?? SupportedCenter(world,p,Stance.Crouch);
            if (floorCenter is not Vector3 center) continue;
            if (!positions.Add(((int)MathF.Round(center.X/2),(int)MathF.Round(center.Y/2),(int)MathF.Round(center.Z/2)))) continue;
            var sample=new Sample(nodes.Count,center,stand.HasValue);
            nodes.Add(new(sample.Id,sample.Center));
            samples.Add(sample);
            var cell=Cell(center);
            if (!cells.TryGetValue(cell,out var list)) cells[cell]=list=new();
            list.Add(sample);
        }

        var pairs=new HashSet<(int Low,int High,Stance Posture)>();
        foreach (var a in samples)
        {
            var (cx,cy,cz)=Cell(a.Center);
            // Keep clear neighbors in each compass sector and distance band, even
            // when many tiny stair faces are closer than the next open corridor.
            var choices=new Dictionary<(int Sector,int Band,Stance Pose),(Sample Other,float D2)>();
            for (int x=cx-1;x<=cx+1;x++)
            for (int y=cy-1;y<=cy+1;y++)
            for (int z=cz-1;z<=cz+1;z++)
            {
                if (!cells.TryGetValue((x,y,z),out var nearby)) continue;
                foreach (var b in nearby)
                {
                    if (a.Id==b.Id) continue;
                    var delta=b.Center-a.Center;
                    float d2=delta.LengthSquared(), flat2=delta.X*delta.X+delta.Y*delta.Y;
                    if (d2>Reach*Reach || Math.Abs(delta.Z)>Math.Sqrt(flat2)+Shape.StepHeight) continue;
                    int sector=(int)Math.Floor((Math.Atan2(delta.Y,delta.X)+Math.PI)*4/Math.PI+.5)%8;
                    int band=d2<=Grid*Grid*1.1f ? 0 : 1;
                    Stance posture=a.Stand && b.Stand ? Stance.Stand : Stance.Crouch;
                    var key=(sector,band,posture);
                    if (choices.TryGetValue(key,out var old) && old.D2<=d2) continue;
                    var shift=Vector3.UnitZ*(Shape.StandHalfHeight-Shape.HalfHeight(posture));
                    var eyeLine=world.TraceRay(a.Center-shift,b.Center-shift);
                    if (eyeLine.StartSolid || eyeLine.Fraction<1) continue;
                    choices[key]=(b,d2);
                }
            }
            foreach (var (key,v) in choices)
            {
                int other=v.Other.Id;
                pairs.Add((Math.Min(a.Id,other),Math.Max(a.Id,other),key.Pose));
            }
        }
        var links=ImmutableArray.CreateBuilder<NavLink>();
        foreach (var pair in pairs.OrderBy(p=>p.Low).ThenBy(p=>p.High).ThenBy(p=>p.Posture))
        {
            links.Add(new(pair.Low,pair.High,pair.Posture,false));
            links.Add(new(pair.High,pair.Low,pair.Posture,false));
        }
        return new NavGraph(nodes.ToImmutable(),links.ToImmutable());
    }
}
