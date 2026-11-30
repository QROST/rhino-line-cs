using System.Numerics;
using LineCs.Contracts;
using LineCs.Movement;

namespace LineCs.GameCore;

internal static class GameCoreGeometry
{
    private const float Range = 4096;
    public static float WorldHitDistance(ICollision collision, Vector3 eye, Vector3 direction)
    {
        var ray = collision.TraceRay(eye, eye + Range * direction);
        return ray.StartSolid || ray.AllSolid ? 0 : Range * ray.Fraction;
    }

    public static float IntersectActor(Vector3 eye, Vector3 direction, CharacterState actor)
    {
        var shape = CharacterShapeProfile.GoldSrc;
        var half = new Vector3(shape.Radius, shape.Radius, shape.HalfHeight(actor.Posture));
        var low = actor.Center - half;
        var high = actor.Center + half;
        float enter = 0, exit = Range;
        for (int axis = 0; axis < 3; axis++)
        {
            if (MathF.Abs(direction[axis]) < 1e-8f)
            {
                if (eye[axis] < low[axis] || eye[axis] > high[axis]) return float.PositiveInfinity;
                continue;
            }
            var a = (low[axis] - eye[axis]) / direction[axis];
            var b = (high[axis] - eye[axis]) / direction[axis];
            enter = MathF.Max(enter, MathF.Min(a, b));
            exit = MathF.Min(exit, MathF.Max(a, b));
            if (exit < enter) return float.PositiveInfinity;
        }
        return enter;
    }
}
