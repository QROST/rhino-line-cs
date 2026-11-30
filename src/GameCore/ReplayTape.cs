using System.Collections.Immutable;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LineCs.Contracts;

namespace LineCs.GameCore;

internal static class CanonicalDigest
{
    internal static string Hash(Action<BinaryWriter> append)
    {
        using var data = new MemoryStream();
        using (var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true))
            append(writer);
        return Convert.ToHexString(SHA256.HashData(data.GetBuffer().AsSpan(0, checked((int)data.Length))));
    }

    internal static void Write(BinaryWriter w, Vector3 v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
    }

    internal static void Write(BinaryWriter w, ItemView item)
    {
        w.Write(item.Id);
        Write(w, item.Center);
        w.Write(item.Kind);
    }

    internal static string Definition(MatchDefinition match) => Hash(w =>
    {
        var scene = match.Scene;
        var map = scene.Identity;
        if (scene.Collision is not ICollisionIdentity identity || identity.CollisionSha256 is not { Length: 64 } hash
            || !hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("Replay needs a collision backend with a 64-digit SHA-256 fingerprint.");
        w.Write(hash.ToUpperInvariant());
        w.Write(map.Name);
        w.Write(map.Version);
        w.Write(map.Bytes ?? -1);
        w.Write(map.Sha256 ?? "");
        w.Write(match.RulesId);
        match.Rules.Write(w);
        w.Write(match.Demolition != null);
        match.Demolition?.Write(w);
        w.Write(match.LocalActorId);
        w.Write(match.Spawns.Length);
        foreach (var spawn in match.Spawns)
        {
            w.Write((int)spawn.Team);
            Write(w, spawn.Center);
            w.Write(spawn.Yaw);
        }
        w.Write(match.Pickups.Length);
        foreach (var item in match.Pickups)
            Write(w, item);
        w.Write(scene.VisibleEdges.Length);
        foreach (var edge in scene.VisibleEdges)
        {
            Write(w, edge.A);
            Write(w, edge.B);
        }
        w.Write(scene.DepthMesh.Length);
        foreach (var tri in scene.DepthMesh)
        {
            Write(w, tri.A);
            Write(w, tri.B);
            Write(w, tri.C);
        }
        w.Write(scene.Navigation.Nodes.Length);
        foreach (var node in scene.Navigation.Nodes)
        {
            w.Write(node.Id);
            Write(w, node.Center);
        }
        w.Write(scene.Navigation.Links.Length);
        foreach (var link in scene.Navigation.Links)
        {
            w.Write(link.From);
            w.Write(link.To);
            w.Write((int)link.Posture);
            w.Write(link.TraversalVerified);
        }
    });
}

public readonly record struct ReplayFrame(long Tick, InputCommand Input, string StateSha256);
public sealed record ReplayTape(int Schema, int SimulationVersion, int TickRate, ulong Seed, string MatchSha256,
    long FinalTick, string FinalStateSha256, ImmutableArray<ReplayFrame> Frames)
{
    public static ReplayTape Record(GameSession session, IEnumerable<InputCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(commands);
        if (session.Snapshot.Tick != 0)
            throw new ArgumentException("Replay recording must start at tick zero.", nameof(session));
        var matchHash = CanonicalDigest.Definition(session.Definition);
        var frames = ImmutableArray.CreateBuilder<ReplayFrame>();
        string state = CanonicalDigest.Hash(session.WriteState);
        foreach (var input in commands)
        {
            var frame = session.Step(input);
            state = CanonicalDigest.Hash(session.WriteState);
            frames.Add(new ReplayFrame(frame.Tick, input, state));
        }
        return new ReplayTape(1, GameSession.SimulationVersion, FixedTickClock.TicksPerSecond, session.Seed,
            matchHash, session.Snapshot.Tick, state, frames.ToImmutable());
    }

    public GameSession Verify(MatchDefinition match)
    {
        if (Schema != 1 || SimulationVersion != GameSession.SimulationVersion || TickRate != FixedTickClock.TicksPerSecond
            || Frames.IsDefault || FinalTick != Frames.Length || MatchSha256 != CanonicalDigest.Definition(match))
            throw new InvalidDataException("Replay header or match definition mismatch.");
        var session = new GameSession(match, Seed);
        string state = CanonicalDigest.Hash(session.WriteState);
        foreach (var frame in Frames)
        {
            if (frame.Tick != session.Snapshot.Tick + 1)
                throw new InvalidDataException($"Replay tick discontinuity at {frame.Tick}.");
            session.Step(frame.Input);
            state = CanonicalDigest.Hash(session.WriteState);
            if (state != frame.StateSha256)
                throw new InvalidDataException($"Replay state mismatch at tick {frame.Tick}.");
        }
        if (state != FinalStateSha256)
            throw new InvalidDataException("Replay final state mismatch.");
        return session;
    }

    public void Save(Stream destination) => JsonSerializer.Serialize(destination, this);
    public static ReplayTape Read(Stream source) =>
        JsonSerializer.Deserialize<ReplayTape>(source) ?? throw new InvalidDataException("Replay is empty.");
}
