using System.Numerics;
using LineCs.Contracts;

namespace LineCs.Movement;

public readonly record struct CharacterState(Vector3 Center, Vector3 Velocity, Stance Posture, bool Grounded);

public static class CharacterController
{
    public const float SecondsPerTick = 1f / 60;
    private static readonly CharacterShapeProfile Shape = CharacterShapeProfile.GoldSrc;
    private static readonly Vector3 Up = Vector3.UnitZ;

    // Player movement and waypoint validation use this same center-space sweep.
    public static CharacterState Step(ICollision world, CharacterState state, Vector2 wishVelocity, bool jump, bool crouch)
    {
        var position = state.Center;
        var posture = crouch ? Stance.Crouch : Stance.Stand;
        if (posture != state.Posture)
        {
            var candidate = position + Up * (Shape.HalfHeight(posture) - Shape.HalfHeight(state.Posture));
            var fit = world.TraceHull(candidate, candidate, posture);
            if (fit.StartSolid || fit.AllSolid) posture = state.Posture;
            else position = candidate;
        }

        var ground = world.TraceHull(position, position - 2 * Up, posture);
        var grounded = state.Velocity.Z <= 0 && Walkable(ground);
        var velocity = new Vector3(wishVelocity, grounded ? 0 : state.Velocity.Z);
        if (grounded && jump) velocity.Z = 268;
        else if (grounded)
        {
            // Follow the plane in both directions, preserving requested horizontal speed.
            velocity.Z = -(velocity.X * ground.Normal.X + velocity.Y * ground.Normal.Y) / ground.Normal.Z;
        }
        else velocity.Z -= 800 * SecondsPerTick;

        var moved = Slide(world, position, velocity, posture);
        if (grounded && !jump && moved.HitWall && wishVelocity.LengthSquared() > 0)
        {
            var step = Up * (Shape.StepHeight + Shape.Skin);
            var headroom = world.TraceHull(position, position + step, posture);
            if (!headroom.StartSolid && !headroom.AllSolid)
            {
                var raised = position + step * headroom.Fraction;
                var upper = Slide(world, raised, new Vector3(wishVelocity, 0), posture);
                var down = -Up * (Shape.StepHeight + 2 * Shape.Skin);
                var landing = world.TraceHull(upper.Center, upper.Center + down, posture);
                if (Walkable(landing) && DistanceXY(position, upper.Center) > DistanceXY(position, moved.Center))
                    moved = (upper.Center + down * landing.Fraction, upper.Velocity, false);
            }
        }

        var snap = grounded && !jump ? Shape.StepHeight + Shape.Skin : 2f;
        var support = world.TraceHull(moved.Center, moved.Center - Up * snap, posture);
        var supported = Walkable(support) && ((grounded && !jump) || moved.Velocity.Z <= 0);
        return supported
            ? new(moved.Center - Up * (snap * support.Fraction), new(moved.Velocity.X, moved.Velocity.Y, 0), posture, true)
            : new(moved.Center, moved.Velocity, posture, false);
    }

    private static bool Walkable(Trace trace) => !trace.StartSolid && !trace.AllSolid
        && trace.Fraction < 1 && trace.Normal.Z >= Shape.WalkableNormalZ;
    private static float DistanceXY(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Y - b.Y).LengthSquared();

    private static (Vector3 Center, Vector3 Velocity, bool HitWall) Slide(ICollision world, Vector3 start, Vector3 velocity, Stance posture)
    {
        var position = start;
        var remaining = SecondsPerTick;
        var wall = false;
        Span<Vector3> planes = stackalloc Vector3[4];
        int count = 0;
        for (var pass = 0; pass < planes.Length && velocity.LengthSquared() > 1e-8f; pass++)
        {
            var end = position + velocity * remaining;
            var trace = world.TraceHull(position, end, posture);
            if (trace.AllSolid || trace.StartSolid) return (position, Vector3.Zero, true);
            position = Vector3.Lerp(position, end, trace.Fraction);
            if (trace.Fraction >= 1) break;
            remaining *= 1 - trace.Fraction;
            var normal = trace.Normal;
            if (normal.Z >= 0 && normal.Z < Shape.WalkableNormalZ)
            {
                wall = true;
                normal = Vector3.Normalize(new Vector3(normal.X, normal.Y, 0));
            }
            planes[count++] = normal;
            var incoming = velocity;
            velocity = Vector3.Zero;
            for (var index = 0; index < count; index++)
            {
                var clipped = incoming - planes[index] * MathF.Min(0, Vector3.Dot(incoming, planes[index]));
                var clear = true;
                for (var other = 0; other < count; other++)
                    if (Vector3.Dot(clipped, planes[other]) < -0.0001f) clear = false;
                if (clear) { velocity = clipped; break; }
            }
            if (velocity == Vector3.Zero && count == 2)
            {
                var crease = Vector3.Cross(planes[0], planes[1]);
                if (crease.LengthSquared() > 0.0001f)
                    velocity = crease * (Vector3.Dot(incoming, crease) / crease.LengthSquared());
            }
        }
        return (position, velocity, wall);
    }
}
