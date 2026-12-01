using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;
using LineCs.Movement;

namespace LineCs.GameCore;

public readonly record struct MatchEvent(string Kind, int ActorId, int SubjectId = -1);
public sealed partial class GameSession
{
    public const int SimulationVersion = 7;
    private const Buttons KnownButtons = Buttons.Forward | Buttons.Back | Buttons.Left | Buttons.Right |
        Buttons.Fire | Buttons.Jump | Buttons.Crouch | Buttons.Use;
    private readonly Fighter[] fighters;
    private readonly BotMemory[] botMemory;
    private readonly BotNavigator navigator;
    private readonly Dictionary<Team, Vector3[]> opposingSpawns;
    private readonly InputCommand[] commands;
    private readonly int[] damage;
    private readonly bool[] available;
    private readonly List<MatchEvent> events = new();
    private const int TraceLifetimeTicks = 6;
    private const int StartingHealth = 100;
    private readonly List<ShotTrace> recentShots = new();
    private readonly List<GameSound> sounds = new();
    private long tick, roundStart, restartAt;
    private int round = 1;
    private string outcome = "";

    public MatchDefinition Definition { get; }
    public ulong Seed { get; }
    public RenderSnapshot Snapshot { get; private set; }
    public ImmutableArray<MatchEvent> LastEvents { get; private set; } = [];

    private sealed class Fighter
    {
        internal CharacterState Motion;
        internal float Yaw, Pitch, StrideFraction;
        internal int Health, Ammo;
        internal long NextShot;
        internal Buttons Held;
    }

    public GameSession(MatchDefinition definition, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition.Validate();
        Definition = definition;
        Seed = seed;
        fighters = definition.Spawns.Select(_ => new Fighter()).ToArray();
        botMemory = new BotMemory[fighters.Length];
        navigator = new BotNavigator(definition.Scene);
        opposingSpawns = Enum.GetValues<Team>().ToDictionary(team => team, team => definition.Spawns
            .Where(s => s.Team != team).Select(s => s.Center).ToArray());
        commands = new InputCommand[fighters.Length];
        damage = new int[fighters.Length];
        available = new bool[definition.Pickups.Length];
        ResetRound();
        Snapshot = Publish();
    }

    public RenderSnapshot Step(InputCommand input)
    {
        if (!float.IsFinite(input.YawDelta) || !float.IsFinite(input.PitchDelta) || (input.Held & ~KnownButtons) != 0)
            throw new ArgumentOutOfRangeException(nameof(input));
        tick = checked(tick + 1);
        events.Clear();
        sounds.Clear();
        int expired = 0;
        while (expired < recentShots.Count && tick - recentShots[expired].Tick >= TraceLifetimeTicks) expired++;
        if (expired > 0) recentShots.RemoveRange(0, expired);
        if (outcome.Length == 0)
            AdvanceLive(input);
        else if (tick >= restartAt)
        {
            round++;
            ResetRound();
            events.Add(new MatchEvent("round-start", -1));
        }
        LastEvents = events.ToImmutableArray();
        Snapshot = Publish();
        return Snapshot;
    }

    private void AdvanceLive(InputCommand local)
    {
        Array.Clear(damage);
        for (int id = 0; id < fighters.Length; id++)
            commands[id] = id == Definition.LocalActorId ? local : BotCommand(id);
        for (int id = 0; id < fighters.Length; id++)
        {
            if (fighters[id].Health <= 0) continue;
            Move(id, commands[id]);
            CollectItem(id);
        }
        // All shots observe the same post-movement, pre-damage actor table.
        for (int id = 0; id < fighters.Length; id++)
            if (fighters[id].Health > 0 && commands[id].Held.HasFlag(Buttons.Fire))
                Shoot(id);
        bool tAlive = false, ctAlive = false;
        for (int id = 0; id < fighters.Length; id++)
        {
            var actor = fighters[id];
            if (actor.Health > 0 && damage[id] > 0)
            {
                actor.Health = Math.Max(0, actor.Health - damage[id]);
                events.Add(new MatchEvent(actor.Health == 0 ? "eliminated" : "damaged", id));
            }
            if (actor.Health <= 0) continue;
            if (Definition.Spawns[id].Team == Team.T) tAlive = true;
            else ctAlive = true;
        }
        if (demolition != null)
            outcome = UpdateObjective();
        else if (!tAlive || !ctAlive || tick - roundStart >= Definition.Rules.RoundTicks)
            outcome = tAlive == ctAlive ? "draw" : tAlive ? "T" : "CT";
        if (outcome.Length > 0)
        {
            restartAt = tick + Definition.Rules.IntermissionTicks;
            events.Add(new MatchEvent("round-end", -1));
        }
    }

    private void Move(int id, InputCommand input)
    {
        var a = fighters[id];
        a.Yaw = (float)Math.IEEERemainder((double)a.Yaw + input.YawDelta, 2 * Math.PI);
        a.Pitch = (float)Math.Clamp((double)a.Pitch + input.PitchDelta, -1.52, 1.52);
        var b = input.Held;
        float forward = Axis(b, Buttons.Forward, Buttons.Back);
        float left = Axis(b, Buttons.Left, Buttons.Right);
        var facing = new Vector2(MathF.Cos(a.Yaw), MathF.Sin(a.Yaw));
        var wish = facing * forward + new Vector2(-facing.Y, facing.X) * left;
        if (wish.LengthSquared() > 1) wish = Vector2.Normalize(wish);
        bool crouch = b.HasFlag(Buttons.Crouch);
        bool jump = b.HasFlag(Buttons.Jump) && !a.Held.HasFlag(Buttons.Jump);
        float speed = Definition.Rules.MoveSpeed * (crouch ? 0.45f : 1);
        if (id != Definition.LocalActorId && botMemory[id].WasWalking)
        {
            var m = botMemory[id];
            var target = m.Route[m.Index].Center;
            var remaining = new Vector2(target.X - a.Motion.Center.X, target.Y - a.Motion.Center.Y).Length();
            // Match the verified traversal pace and land the last fractional step on the waypoint.
            speed = MathF.Min(MathF.Min(speed, 180), remaining * FixedTickClock.TicksPerSecond);
        }
        var previous = a.Motion;
        a.Motion = CharacterController.Step(Definition.Scene.Collision, a.Motion, wish * speed, jump, crouch);
        a.Held = b;
        if (!previous.Grounded || !a.Motion.Grounded)
        {
            a.StrideFraction = 0;
            return;
        }
        var moved = a.Motion.Center - previous.Center;
        float stride = a.Motion.Posture == Stance.Crouch ? 52 : 72;
        a.StrideFraction += new Vector2(moved.X, moved.Y).Length() / stride;
        if (a.StrideFraction >= 1)
        {
            a.StrideFraction %= 1;
            var feet = a.Motion.Center - CharacterShapeProfile.GoldSrc.HalfHeight(a.Motion.Posture) * Vector3.UnitZ;
            sounds.Add(new(tick, id, GameSoundKind.Footstep, feet));
        }
    }

    private static int Axis(Buttons b, Buttons positive, Buttons negative) =>
        (b.HasFlag(positive) ? 1 : 0) - (b.HasFlag(negative) ? 1 : 0);

    private void CollectItem(int id)
    {
        var a = fighters[id];
        if (a.Ammo > 0) return;
        var center = a.Motion.Center;
        float feet = center.Z - CharacterShapeProfile.GoldSrc.HalfHeight(a.Motion.Posture);
        float radius = Definition.Rules.PickupRadius;
        for (int i = 0; i < available.Length; i++)
        {
            if (!available[i]) continue;
            var item = Definition.Pickups[i];
            var dx = center.X - item.Center.X;
            var dy = center.Y - item.Center.Y;
            if (item.Kind != "carbine" || MathF.Abs(feet - item.Center.Z) > 24 || dx * dx + dy * dy > radius * radius)
                continue;
            var reach = Definition.Scene.Collision.TraceRay(center, item.Center + Vector3.UnitZ * 2);
            if (reach.StartSolid || reach.AllSolid || reach.Fraction < 1) continue;
            a.Ammo = Definition.Rules.ClipSize;
            available[i] = false;
            events.Add(new MatchEvent("pickup", id, item.Id));
            return;
        }
    }

    private void Shoot(int id)
    {
        var a = fighters[id];
        if (a.Ammo == 0 || tick < a.NextShot) return;
        a.Ammo--;
        a.NextShot = tick + (id == Definition.LocalActorId ? Definition.Rules.ShotIntervalTicks
            : Math.Max(Definition.Rules.ShotIntervalTicks, Definition.Rules.BotShotIntervalTicks));
        var eye = Eye(a.Motion);
        var direction = new Vector3(MathF.Cos(a.Pitch) * MathF.Cos(a.Yaw), MathF.Cos(a.Pitch) * MathF.Sin(a.Yaw), MathF.Sin(a.Pitch));
        float nearest = GameCoreGeometry.WorldHitDistance(Definition.Scene.Collision, eye, direction);
        int hit = -1;
        var region = HitRegion.None;
        for (int other = 0; other < fighters.Length; other++)
        {
            if (other == id || fighters[other].Health <= 0) continue;
            var candidate = GameCoreGeometry.IntersectActor(eye, direction, fighters[other].Motion, fighters[other].Yaw);
            if (candidate.Distance < nearest)
            {
                hit = other;
                nearest = candidate.Distance;
                region = candidate.Region;
            }
        }
        // Friendly bodies stop this ray; this profile disables friendly damage.
        int contribution = 0;
        if (hit >= 0 && Definition.Spawns[hit].Team != Definition.Spawns[id].Team)
        {
            contribution = region == HitRegion.Head ? StartingHealth : Definition.Rules.ShotDamage;
            damage[hit] += contribution;
        }
        recentShots.Add(new ShotTrace(tick, id, eye, eye + direction * nearest, hit, region, contribution));
        sounds.Add(new(tick, id, GameSoundKind.Shot, eye));
        events.Add(new MatchEvent("shot", id, hit));
    }

    private static Vector3 Eye(CharacterState motion) =>
        motion.Center + Vector3.UnitZ * (motion.Posture == Stance.Stand ? 22 : 10);

    private void ResetRound()
    {
        recentShots.Clear();
        sounds.Clear();
        roundStart = tick;
        restartAt = 0;
        outcome = "";
        Array.Fill(available, true);
        Array.Clear(commands);
        Array.Clear(damage);
        for (int i = 0; i < fighters.Length; i++)
        {
            var spawn = Definition.Spawns[i];
            var a = fighters[i];
            a.Motion = new CharacterState(spawn.Center, Vector3.Zero, Stance.Stand, false);
            a.Yaw = spawn.Yaw;
            a.Pitch = 0;
            a.Health = StartingHealth;
            a.StrideFraction = 0;
            a.Ammo = Definition.Rules.SpawnAmmo;
            a.NextShot = 0;
            a.Held = Buttons.None;
            botMemory[i] = new BotMemory { LastCenter = spawn.Center };
        }
        StartObjective();
    }

    private RenderSnapshot Publish()
    {
        var actors = ImmutableArray.CreateBuilder<ActorView>(fighters.Length);
        for (int i = 0; i < fighters.Length; i++)
        {
            var a = fighters[i];
            actors.Add(new ActorView(i, Definition.Spawns[i].Team, a.Motion.Center, a.Yaw, a.Motion.Posture, a.Health));
        }
        var items = ImmutableArray.CreateBuilder<ItemView>();
        for (int i = 0; i < available.Length; i++)
            if (available[i]) items.Add(Definition.Pickups[i]);
        AddObjectiveItems(items);
        var local = fighters[Definition.LocalActorId];
        return new RenderSnapshot(tick, round, outcome.Length == 0 ? "live" : "round-over", actors.MoveToImmutable(),
            items.ToImmutable(), Definition.LocalActorId, local.Pitch, local.Ammo, outcome)
        {
            ObjectiveHud = ObjectiveHud(),
            RecentShots = recentShots.ToImmutableArray(),
            Sounds = sounds.ToImmutableArray()
        };
    }

    internal void WriteState(BinaryWriter w)
    {
        w.Write(Seed);
        w.Write(tick);
        w.Write(round);
        w.Write(roundStart);
        w.Write(restartAt);
        w.Write(outcome);
        w.Write(fighters.Length);
        foreach (var a in fighters)
        {
            CanonicalDigest.Write(w, a.Motion.Center);
            CanonicalDigest.Write(w, a.Motion.Velocity);
            w.Write((int)a.Motion.Posture);
            w.Write(a.Motion.Grounded);
            w.Write(a.Yaw);
            w.Write(a.Pitch);
            w.Write(a.Health);
            w.Write(a.Ammo);
            w.Write(a.NextShot);
            w.Write(a.StrideFraction);
            w.Write((int)a.Held);
        }
        w.Write(recentShots.Count);
        foreach (var shot in recentShots)
        {
            w.Write(shot.Tick); w.Write(shot.ShooterId);
            CanonicalDigest.Write(w, shot.Start); CanonicalDigest.Write(w, shot.End);
            w.Write(shot.HitActorId); w.Write((int)shot.Region); w.Write(shot.Damage);
        }
        w.Write(sounds.Count);
        foreach (var sound in sounds)
        {
            w.Write(sound.Tick); w.Write(sound.ActorId); w.Write((int)sound.Kind);
            CanonicalDigest.Write(w, sound.Position);
        }
        WriteObjectiveState(w);
        foreach (var memory in botMemory) memory.Write(w);
        w.Write(available.Length);
        foreach (bool visible in available) w.Write(visible);
    }
}
