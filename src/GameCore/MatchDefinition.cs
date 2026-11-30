using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;

namespace LineCs.GameCore;

public readonly record struct SpawnPoint(Team Team, Vector3 Center, float Yaw);
public sealed record MatchDefinition(SceneGeometry Scene, string RulesId, ImmutableArray<SpawnPoint> Spawns,
    ImmutableArray<ItemView> Pickups, int LocalActorId = 0, ArenaRules? RuleProfile = null,
    DemolitionSetup? Demolition = null)
{
    public ArenaRules Rules => RuleProfile ?? ArenaRules.Training;

    internal void Validate()
    {
        Rules.Validate();
        ArgumentNullException.ThrowIfNull(Scene);
        ArgumentException.ThrowIfNullOrWhiteSpace(RulesId);
        ArgumentException.ThrowIfNullOrWhiteSpace(Scene.Identity.Version);
        if (Spawns.IsDefaultOrEmpty || (uint)LocalActorId >= Spawns.Length || Pickups.IsDefault)
            throw new ArgumentException("Match needs valid spawns, a local actor, and an item list.");
        if (Spawns.Any(s => !Finite(s.Center) || !float.IsFinite(s.Yaw) || !Enum.IsDefined(s.Team)))
            throw new ArgumentException("Invalid spawn.");
        if (Pickups.Any(i => !Finite(i.Center) || string.IsNullOrWhiteSpace(i.Kind))
            || Pickups.DistinctBy(i => i.Id).Count() != Pickups.Length)
            throw new ArgumentException("Item IDs must be unique and item specifications valid.");
        Demolition?.Validate(this);
    }

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
