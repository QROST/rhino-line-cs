using System.Collections.Immutable;
using System.Numerics;
using System.Security.Cryptography;
using LineCs.Contracts;

namespace LineCs.Movement;

public readonly record struct SolidBox(Vector3 Min, Vector3 Max);

// Synthetic scenes supply raw (unexpanded) solids. Real BSPs supply a different ICollision.
public sealed class BoxWorld : ICollision, ICollisionIdentity
{
    private readonly ImmutableArray<SolidBox> solids;
    public string CollisionSha256 { get; }

    public BoxWorld(IEnumerable<SolidBox> boxes)
    {
        solids = boxes.ToImmutableArray();
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write("line-cs/expanded-boxes/v1");
        writer.Write(solids.Length);
        foreach (var box in solids)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                if (!float.IsFinite(box.Min[axis]) || !float.IsFinite(box.Max[axis]) || box.Min[axis] >= box.Max[axis])
                    throw new ArgumentException("Solid boxes must have finite positive extents.");
                writer.Write(box.Min[axis]);
                writer.Write(box.Max[axis]);
            }
        }
        writer.Flush();
        CollisionSha256 = Convert.ToHexString(SHA256.HashData(data.ToArray()));
    }

    public Trace TraceRay(Vector3 start, Vector3 end) => Sweep(start, end, Vector3.Zero);

    public Trace TraceHull(Vector3 start, Vector3 end, Stance posture)
    {
        var shape = CharacterShapeProfile.GoldSrc;
        return Sweep(start, end, new(shape.Radius, shape.Radius, shape.HalfHeight(posture)));
    }

    private Trace Sweep(Vector3 start, Vector3 end, Vector3 extent)
    {
        var result = Trace.Clear;
        foreach (var box in solids)
        {
            var hit = Intersect(start, end, box.Min - extent, box.Max + extent);
            if (hit.StartSolid || hit.Fraction < result.Fraction) result = hit;
            if (result.StartSolid) break;
        }
        return result;
    }

    private static Trace Intersect(Vector3 start, Vector3 end, Vector3 min, Vector3 max)
    {
        static bool Inside(Vector3 p, Vector3 a, Vector3 b) => p.X > a.X && p.X < b.X &&
            p.Y > a.Y && p.Y < b.Y && p.Z > a.Z && p.Z < b.Z;
        if (Inside(start, min, max)) return new(0, Vector3.Zero, true, Inside(end, min, max));
        var delta = end - start;
        float enter = float.NegativeInfinity, leave = 1;
        var normal = Vector3.Zero;
        for (var axis = 0; axis < 3; axis++)
        {
            if (delta[axis] == 0)
            {
                if (start[axis] <= min[axis] || start[axis] >= max[axis]) return Trace.Clear;
                continue;
            }
            var a = (min[axis] - start[axis]) / delta[axis];
            var b = (max[axis] - start[axis]) / delta[axis];
            var near = MathF.Min(a, b);
            if (near > enter)
            {
                enter = near;
                normal = axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
                normal *= -MathF.Sign(delta[axis]);
            }
            leave = MathF.Min(leave, MathF.Max(a, b));
            if (enter >= leave) return Trace.Clear;
        }
        return enter >= 0 && enter < 1 ? new(enter, normal, false, false) : Trace.Clear;
    }
}
