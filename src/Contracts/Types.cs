using System.Collections.Immutable;
using System.Numerics;

namespace LineCs.Contracts;

// Positions are native BSP units (X,Y,Z-up). Actor positions are standing/crouched hull centers.
public enum Stance { Stand, Crouch }
public readonly record struct CharacterShapeProfile(float Radius, float StandHalfHeight,
    float CrouchHalfHeight, float StepHeight, float WalkableNormalZ, float Skin)
{
    public static CharacterShapeProfile GoldSrc => new(16, 36, 18, 18, 0.7f, 0.03125f);
    public float HalfHeight(Stance posture) => posture == Stance.Stand ? StandHalfHeight : CrouchHalfHeight;
}
public readonly record struct Trace(float Fraction, Vector3 Normal, bool StartSolid, bool AllSolid)
{
    public static Trace Clear => new(1, Vector3.Zero, false, false);
}
public interface ICollision
{
    Trace TraceHull(Vector3 start, Vector3 end, Stance posture);
    Trace TraceRay(Vector3 start, Vector3 end);
}
public readonly record struct Edge(Vector3 A, Vector3 B);
public readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C);
public sealed record MapIdentity(string Name, string Source, string Version, long? Bytes, string? Sha256);
public readonly record struct NavNode(int Id, Vector3 Center);
public readonly record struct NavLink(int From, int To, Stance Posture, bool TraversalVerified);
public sealed record NavGraph(ImmutableArray<NavNode> Nodes, ImmutableArray<NavLink> Links);
public sealed record SceneGeometry(MapIdentity Identity, ImmutableArray<Edge> VisibleEdges,
    ImmutableArray<Triangle> DepthMesh, ICollision Collision, NavGraph Navigation);
[Flags]
public enum Buttons { None=0, Forward=1, Back=2, Left=4, Right=8, Fire=16, Jump=32, Crouch=64, Use=128 }
public readonly record struct InputCommand(Buttons Held, float YawDelta, float PitchDelta);
public enum Team { T, CT }
public readonly record struct ActorView(int Id, Team Team, Vector3 Center, float Yaw, Stance Posture, int Health);
public enum HitRegion { None, Body, Head }
public readonly record struct AvatarBox(Vector3 Min, Vector3 Max);
public static class AvatarGeometry
{
    // Local +X faces forward. Box coordinates are relative to the actor's current hull center.
    public static Vector3 HeadMin => new(-5, -6, 18);
    public static Vector3 HeadMax => new(8, 6, 31);
    public static ImmutableArray<AvatarBox> Body { get; } =
    [
        new(new(-7,-10,-6), new(7,10,17)),
        new(new(-5,-9,-34), new(4,-2,-6)), new(new(-5,2,-34), new(4,9,-6)),
        new(new(-4,-14,0), new(10,-10,15)), new(new(-4,10,0), new(10,14,15))
    ];
    public static float VerticalScale(Stance stance) => stance == Stance.Stand ? 1 : 0.5f;
}
// Damage is this shot's contribution before simultaneous damage is combined.
public readonly record struct ShotTrace(long Tick, int ShooterId, Vector3 Start, Vector3 End,
    int HitActorId, HitRegion Region, int Damage);
public enum GameSoundKind { Shot, Footstep }
public readonly record struct GameSound(long Tick, int ActorId, GameSoundKind Kind, Vector3 Position);
public readonly record struct ItemView(int Id, Vector3 Center, string Kind);
public sealed record RenderSnapshot(long Tick, int Round, string Phase, ImmutableArray<ActorView> Actors,
    ImmutableArray<ItemView> Items, int LocalActorId, float Pitch, int Ammo, string Outcome)
{
    // Traces remain for six ticks. Sounds belong only to the tick that emitted them.
    public ImmutableArray<ShotTrace> RecentShots { get; init; } = [];
    public ImmutableArray<GameSound> Sounds { get; init; } = [];
    public string ObjectiveHud { get; init; } = "";
}

// Replayable backends bind the serialized collision input and the backend revision.
public interface ICollisionIdentity
{
    string CollisionSha256 { get; }
}
