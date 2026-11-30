using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;
using LineCs.Objective;

namespace LineCs.GameCore;

// Centers are reachable standing hull centers. SiteAt retains the selected map's trigger geometry.
public readonly record struct SiteTarget(string Name, Vector3 Center);
public sealed record DemolitionSetup(string ZoneSha256, ImmutableArray<SiteTarget> Sites, Func<Vector3, string?> SiteAt,
    ObjectiveProfile Profile, int CarrierId = 0, ImmutableArray<int> KitActorIds = default)
{
    internal bool HasKit(int id) => !KitActorIds.IsDefault && KitActorIds.Contains(id);
    internal void Validate(MatchDefinition match)
    {
        ArgumentNullException.ThrowIfNull(SiteAt);
        ArgumentNullException.ThrowIfNull(Profile);
        if (ZoneSha256 is not { Length: 64 } || !ZoneSha256.All(Uri.IsHexDigit))
            throw new ArgumentException("Demolition zones need a stable SHA-256 binding.");
        if (Sites.IsDefault || Sites.Length != 2 || !Sites.Select(s => s.Name).ToHashSet().SetEquals(["A", "B"]))
            throw new ArgumentException("The demolition profile requires A and B.");
        foreach (var s in Sites)
            if (!float.IsFinite(s.Center.X) || !float.IsFinite(s.Center.Y) || !float.IsFinite(s.Center.Z) || SiteAt(s.Center) != s.Name)
                throw new ArgumentException($"Target {s.Name} must be inside its actual site volume.");
        if ((uint)CarrierId >= match.Spawns.Length || match.Spawns[CarrierId].Team != Team.T
            || match.Pickups.Any(i => i.Id < 0))
            throw new ArgumentException("Carrier must be a T actor; negative item IDs are reserved for objective markers.");
        if (!KitActorIds.IsDefault && (KitActorIds.Distinct().Count() != KitActorIds.Length
            || KitActorIds.Any(id => (uint)id >= match.Spawns.Length || match.Spawns[id].Team != Team.CT)))
            throw new ArgumentException("Defuse kit assignments must name distinct CT actors.");
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(ZoneSha256.ToUpperInvariant());
        w.Write(CarrierId);
        w.Write(Sites.Length);
        foreach (var s in Sites)
        {
            w.Write(s.Name);
            CanonicalDigest.Write(w, s.Center);
        }
        var kits = KitActorIds.IsDefault ? [] : KitActorIds;
        w.Write(kits.Length);
        foreach (int id in kits.Order()) w.Write(id);
        w.Write(Profile.RoundTicks); w.Write(Profile.PlantTicks); w.Write(Profile.FuseTicks);
        w.Write(Profile.DefuseTicks); w.Write(Profile.KitTicks);
        w.Write(Profile.PickupRange); w.Write(Profile.UseRange);
    }
}
