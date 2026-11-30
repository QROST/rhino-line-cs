using System.Collections.Immutable;
using LineCs.Contracts;

namespace LineCs.GameCore;

public sealed class GameSession
{
    public const int SimulationVersion = 1;
    private const Buttons KnownButtons = Buttons.Forward | Buttons.Back | Buttons.Left | Buttons.Right |
        Buttons.Fire | Buttons.Jump | Buttons.Crouch | Buttons.Use;

    public MatchDefinition Definition { get; }
    public ulong Seed { get; }
    public RenderSnapshot Snapshot { get; private set; }

    public GameSession(MatchDefinition definition, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition.Validate();
        Definition = definition;
        Seed = seed;
        var actors = definition.Spawns.Select((s, id) =>
            new ActorView(id, s.Team, s.Center, s.Yaw, Stance.Stand, 100)).ToImmutableArray();
        Snapshot = new RenderSnapshot(0, 1, "live", actors, definition.Pickups, definition.LocalActorId, 0, 0, "");
    }

    public RenderSnapshot Step(InputCommand input)
    {
        if (!float.IsFinite(input.YawDelta) || !float.IsFinite(input.PitchDelta) || (input.Held & ~KnownButtons) != 0)
            throw new ArgumentOutOfRangeException(nameof(input));
        var previous = Snapshot;
        var actor = previous.Actors[previous.LocalActorId];
        float yaw = (float)Math.IEEERemainder((double)actor.Yaw + input.YawDelta, 2 * Math.PI);
        float pitch = (float)Math.Clamp((double)previous.Pitch + input.PitchDelta, -1.52, 1.52);
        Snapshot = previous with
        {
            Tick = checked(previous.Tick + 1),
            Pitch = pitch,
            Actors = previous.Actors.SetItem(previous.LocalActorId, actor with { Yaw = yaw })
        };
        return Snapshot;
    }

    internal void WriteState(BinaryWriter writer)
    {
        var frame = Snapshot;
        writer.Write(Seed);
        writer.Write(frame.Tick);
        writer.Write(frame.Round);
        writer.Write(frame.Phase);
        writer.Write(frame.Pitch);
        writer.Write(frame.Ammo);
        writer.Write(frame.Outcome);
        writer.Write(frame.LocalActorId);
        writer.Write(frame.Actors.Length);
        foreach (var a in frame.Actors)
        {
            writer.Write(a.Id);
            writer.Write((int)a.Team);
            CanonicalDigest.Write(writer, a.Center);
            writer.Write(a.Yaw);
            writer.Write((int)a.Posture);
            writer.Write(a.Health);
        }
        writer.Write(frame.Items.Length);
        foreach (var i in frame.Items)
            CanonicalDigest.Write(writer, i);
    }
}
