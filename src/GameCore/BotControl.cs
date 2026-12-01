using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;
using LineCs.Movement;

namespace LineCs.GameCore;

public sealed partial class GameSession
{
    private sealed class BotMemory
    {
        internal ImmutableArray<Waypoint> Route = [];
        internal int Index, Stall, Recovery, Patrol, EnemyId = -1;
        internal Vector3 Goal, LastCenter, LastSeen;
        internal long ReplanAt, SeenAt = -1000, ReactAt;
        internal bool WasWalking;
        internal void Write(BinaryWriter w)
        {
            w.Write(Index); w.Write(Stall); w.Write(Recovery); w.Write(Patrol);
            w.Write(ReplanAt); w.Write(SeenAt); w.Write(WasWalking); w.Write(EnemyId); w.Write(ReactAt);
            CanonicalDigest.Write(w, Goal);
            CanonicalDigest.Write(w, LastCenter);
            CanonicalDigest.Write(w, LastSeen);
            w.Write(Route.Length);
            foreach (var waypoint in Route)
            {
                CanonicalDigest.Write(w, waypoint.Center);
                w.Write((int)waypoint.Posture);
            }
        }
    }

    private InputCommand BotCommand(int id)
    {
        var actor = fighters[id];
        if (actor.Health <= 0) return default;
        var m = botMemory[id];
        var center = StandingCenter(actor.Motion);
        m.Stall = m.WasWalking && Vector3.DistanceSquared(center, m.LastCenter) < 0.04f ? m.Stall + 1 : 0;
        m.WasWalking = false;
        m.LastCenter = center;
        if (m.Stall >= 12)
        {
            m.Route = [];
            m.ReplanAt = tick + 12;
            m.Stall = 0;
            m.Recovery = 12;
            events.Add(new MatchEvent("bot-recover", id));
        }
        if (m.Recovery > 0)
        {
            m.Recovery--;
            return new InputCommand(Buttons.Back | ((id & 1) == 0 ? Buttons.Left : Buttons.Right), 0, 0);
        }

        var objective = ObjectiveOrder(id);
        if (objective.Use) return new InputCommand(Buttons.Use, 0, 0);
        if (actor.Ammo > 0 && !objective.Priority)
        {
            int enemy = VisibleOpponent(id, out var aimPoint);
            if (enemy >= 0)
            {
                if (m.EnemyId != enemy)
                {
                    m.EnemyId = enemy;
                    m.ReactAt = tick + Definition.Rules.BotReactionTicks;
                }
                m.LastSeen = StandingCenter(fighters[enemy].Motion);
                m.SeenAt = tick;
                // The bot may resume from a different location after combat.
                m.Route = [];
                m.ReplanAt = 0;
                return Aim(id, aimPoint);
            }
        }
        m.EnemyId = -1;
        Vector3? goal = objective.Goal ?? (actor.Ammo == 0 ? NearestPickup(center) : PatrolGoal(id));
        if (goal == null) return default;
        if (Vector3.DistanceSquared(m.Goal, goal.Value) > 9)
        {
            m.Goal = goal.Value;
            m.Route = [];
            m.Index = 0;
        }
        if (m.Index >= m.Route.Length && tick >= m.ReplanAt)
        {
            m.Route = navigator.Find(center, goal.Value);
            m.Index = 0;
            m.ReplanAt = tick + 30;
            if (m.Route.Length > 1) events.Add(new MatchEvent("bot-route", id));
            if (m.Route.IsEmpty) m.Patrol++;
        }
        while (m.Index < m.Route.Length && actor.Motion.Grounded && Reached(center, m.Route[m.Index].Center)) m.Index++;
        if (m.Index == m.Route.Length)
        {
            if (objective.Goal == null && actor.Ammo > 0 && Reached(center, goal.Value))
            {
                m.Patrol++;
                m.SeenAt = -1000;
            }
            return default;
        }
        var next = m.Route[m.Index];
        var delta = next.Center - center;
        float yaw = (float)Math.IEEERemainder(Math.Atan2(delta.Y, delta.X) - actor.Yaw, 2 * Math.PI);
        m.WasWalking = true;
        return new InputCommand(Buttons.Forward | (next.Posture == Stance.Crouch ? Buttons.Crouch : Buttons.None),
            yaw, -actor.Pitch);
    }

    private int VisibleOpponent(int id, out Vector3 aimPoint)
    {
        var eye = Eye(fighters[id].Motion);
        float nearest = float.PositiveInfinity;
        int target = -1;
        aimPoint = default;
        for (int other = 0; other < fighters.Length; other++)
        {
            var candidate = fighters[other];
            if (candidate.Health <= 0 || Definition.Spawns[id].Team == Definition.Spawns[other].Team) continue;
            float distance = Vector3.Distance(eye, candidate.Motion.Center);
            if (distance >= nearest || distance > 4096 || distance < 0.01f) continue;
            var point = GameCoreGeometry.AimPoint(candidate.Motion, candidate.Yaw, HitRegion.Body);
            if (!SightlineClear(id, eye, point))
            {
                point = GameCoreGeometry.AimPoint(candidate.Motion, candidate.Yaw, HitRegion.Head);
                if (!SightlineClear(id, eye, point)) continue;
            }
            nearest = distance;
            target = other;
            aimPoint = point;
        }
        return target;
    }

    private bool SightlineClear(int id, Vector3 eye, Vector3 point)
    {
        var trace = Definition.Scene.Collision.TraceRay(eye, point);
        if (trace.StartSolid || trace.AllSolid || trace.Fraction < 1) return false;
        float distance = Vector3.Distance(eye, point);
        if (distance < 0.01f) return false;
        var direction = (point - eye) / distance;
        for (int ally = 0; ally < fighters.Length; ally++)
            if (ally != id && fighters[ally].Health > 0 && Definition.Spawns[ally].Team == Definition.Spawns[id].Team
                && GameCoreGeometry.IntersectActor(eye, direction, fighters[ally].Motion, fighters[ally].Yaw).Distance < distance)
                return false;
        return true;
    }

    private InputCommand Aim(int id, Vector3 aimPoint)
    {
        var actor = fighters[id];
        var delta = aimPoint - Eye(actor.Motion);
        float yawError = (float)Math.IEEERemainder(Math.Atan2(delta.Y, delta.X) - actor.Yaw, 2 * Math.PI);
        float pitchError = MathF.Atan2(delta.Z, new Vector2(delta.X, delta.Y).Length()) - actor.Pitch;
        float yaw = Math.Clamp(yawError, -0.12f, 0.12f);
        float pitch = Math.Clamp(pitchError, -0.08f, 0.08f);
        // Stagger reaction ticks using only recorded seed, stable actor ID and round.
        bool ready = tick >= botMemory[id].ReactAt && (tick + (long)((Seed % 7 + (uint)(id * 11 + round)) % 7)) % 7 == 0;
        bool aligned = MathF.Abs(yawError - yaw) < 0.04f && MathF.Abs(pitchError - pitch) < 0.04f;
        return new InputCommand(ready && aligned ? Buttons.Fire : Buttons.None, yaw, pitch);
    }

    private Vector3? NearestPickup(Vector3 center)
    {
        int best = -1;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < available.Length; i++)
        {
            if (!available[i] || Definition.Pickups[i].Kind != "carbine") continue;
            var p = Definition.Pickups[i].Center;
            float distance = Vector3.DistanceSquared(center, p);
            if (distance < nearest) { best = i; nearest = distance; }
        }
        if (best < 0) return null;
        var item = Definition.Pickups[best].Center;
        var high = item + Vector3.UnitZ * CharacterShapeProfile.GoldSrc.StandHalfHeight;
        var low = high - Vector3.UnitZ * 48;
        var support = Definition.Scene.Collision.TraceHull(high, low, Stance.Stand);
        return support.StartSolid || support.AllSolid || support.Fraction >= 1 ? null : Vector3.Lerp(high, low, support.Fraction);
    }

    private Vector3 PatrolGoal(int id)
    {
        var memory = botMemory[id];
        if (tick - memory.SeenAt < 180) return memory.LastSeen;
        var opposing = opposingSpawns[Definition.Spawns[id].Team];
        if (opposing.Length == 0) return StandingCenter(fighters[id].Motion);
        ulong index = Seed + (uint)id + (uint)memory.Patrol;
        return opposing[index % (uint)opposing.Length];
    }

    private static Vector3 StandingCenter(CharacterState motion) =>
        motion.Center + Vector3.UnitZ * (CharacterShapeProfile.GoldSrc.StandHalfHeight - CharacterShapeProfile.GoldSrc.HalfHeight(motion.Posture));
    private static bool Reached(Vector3 current, Vector3 target) =>
        MathF.Abs(current.Z - target.Z) <= 2 && new Vector2(current.X - target.X, current.Y - target.Y).LengthSquared() <= 0.1f * 0.1f;
}
