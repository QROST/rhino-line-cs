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

    public static Vector3 AimPoint(CharacterState actor, float yaw, HitRegion region)
    {
        float zScale = AvatarGeometry.VerticalScale(actor.Posture);
        if (region == HitRegion.Body) return actor.Center + Vector3.UnitZ * (12 * zScale);
        var middle = (AvatarGeometry.HeadMin + AvatarGeometry.HeadMax) * 0.5f;
        return actor.Center + new Vector3(MathF.Cos(yaw) * middle.X, MathF.Sin(yaw) * middle.X, middle.Z * zScale);
    }

    public static (float Distance, HitRegion Region) IntersectActor(Vector3 eye, Vector3 direction, CharacterState actor, float yaw)
    {
        float zScale = AvatarGeometry.VerticalScale(actor.Posture);
        var (sin, cos) = MathF.SinCos(yaw);
        Vector3 Local(Vector3 v) => new(cos * v.X + sin * v.Y, cos * v.Y - sin * v.X, v.Z / zScale);
        var origin = Local(eye - actor.Center);
        var ray = Local(direction);
        float head = BoxDistance(origin, ray, AvatarGeometry.HeadMin, AvatarGeometry.HeadMax);
        float body = float.PositiveInfinity;
        foreach (var box in AvatarGeometry.Body)
            body = MathF.Min(body, BoxDistance(origin, ray, box.Min, box.Max));
        return head < body ? (head, HitRegion.Head) : (body, float.IsFinite(body) ? HitRegion.Body : HitRegion.None);
    }

    private static float BoxDistance(Vector3 eye, Vector3 direction, Vector3 low, Vector3 high)
    {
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
