using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.MapCompiler;
using LineCs.Navigation;
using LineCs.Objective;

namespace LineCs.MapPlay;

public static partial class SelectedMaps
{
    public const string Iceworld = "fy_iceworld";
    public const string Dust2 = "de_dust2";
    private const string IceHash = "d36fe2c8cb774a08c0ab25af403204162596d5729a74d22dd68946d382a69481";
    private const string DustHash = "15945389528d113562ede0a2c80647ebfa799079ed1c05a25379bcf84e4e9286";

    public static GameSession Load(string bspPath, string mapKey, ulong seed=1)
    {
        var map = mapKey switch {
            Iceworld => GoldSrcMap.Load(bspPath,"Half-Life.fr / 17Buddies; CSBoost byte-matched","classic 12+12, 2001-11-25 archive member",IceHash),
            Dust2 => GoldSrcMap.Load(bspPath,"GameSphere CS 1.6 FastDL","CS 1.6 community distribution",DustHash),
            _ => throw new InvalidDataException("Unknown selected map.")
        };
        var scene = map.Geometry;
        var verified = scene with {Navigation=NavRoutes.Verify(scene.Collision,scene.Navigation)};
        if (mapKey==Iceworld) return MakeIceworld(map,verified,seed);
        var spawns = ImmutableArray.CreateBuilder<SpawnPoint>();
        foreach (var (name,team) in new[]{("info_player_deathmatch",Team.T),("info_player_start",Team.CT)})
        {
            var starts = map.Entities.Where(e=>e.ClassName==name).ToArray();
            if (starts.Length<5) throw new InvalidDataException($"Missing five {team} spawns.");
            // Spread five actors over the map's own spawn sequence, preserving authored angles.
            for (int i=0;i<5;i++)
            {
                var entity=starts[i*starts.Length/5];
                var center = Settle(scene.Collision,entity.Origin);
                string? yaw = entity.Properties.GetValueOrDefault("angles")?.Split(' ',StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1)
                    ?? entity.Properties.GetValueOrDefault("angle");
                float degrees = yaw is null ? 0 : float.Parse(yaw,CultureInfo.InvariantCulture);
                spawns.Add(new(team,center,degrees*MathF.PI/180));
            }
        }
        return MakeDust(map,verified,spawns.ToImmutable(),seed);
    }

    private static GameSession MakeIceworld(GoldSrcMap map, SceneGeometry scene, ulong seed)
    {
        var pickups=ImmutableArray.CreateBuilder<ItemView>();
        foreach (var entity in map.Entities.Where(e=>e.ClassName=="armoury_entity"))
        {
            var end=entity.Origin-Vector3.UnitZ*256;
            var floor=scene.Collision.TraceRay(entity.Origin,end);
            if(floor.StartSolid || floor.Fraction>=1) throw new InvalidDataException("Unplaceable armoury entity.");
            // Profile v1 uses one virtual pickup type at each authored armoury location.
            var center=Vector3.Lerp(entity.Origin,end,floor.Fraction)+Vector3.UnitZ*4;
            pickups.Add(new(pickups.Count,center,"carbine"));
        }
        // Indices address the original entities of this SHA-locked BSP. Use five
        // distinct rear-row positions per team and look diagonally along the armoury.
        // Player zero faces a weapon in a lane with no other T spawning on it.
        var spawns = ImmutableArray.CreateBuilder<SpawnPoint>(10);
        void AddRow(Team team, string className, (int Spawn, int Weapon)[] slots)
        {
            var starts = map.Entities.Where(e=>e.ClassName==className).ToArray();
            foreach (var (spawn,weapon) in slots)
            {
                var center = Settle(scene.Collision,starts[spawn].Origin);
                var aim = pickups[weapon].Center-center;
                spawns.Add(new(team,center,MathF.Atan2(aim.Y,aim.X)));
            }
        }
        AddRow(Team.T,"info_player_deathmatch",[(2,9),(1,10),(6,7),(9,6),(10,8)]);
        AddRow(Team.CT,"info_player_start",[(8,3),(10,4),(2,1),(1,0),(0,2)]);
        return new GameSession(new(scene,"iceworld-ground-skirmish-v2",spawns.MoveToImmutable(),pickups.ToImmutable()),seed);
    }

    private static Vector3 Settle(ICollision world,Vector3 start)
    {
        var end=start-Vector3.UnitZ*192;
        var floor=world.TraceHull(start,end,Stance.Stand);
        if(floor.StartSolid || floor.Fraction>=1 || floor.Normal.Z<CharacterShapeProfile.GoldSrc.WalkableNormalZ)
            throw new InvalidDataException($"Spawn {start} has no valid standing hull support.");
        return Vector3.Lerp(start,end,floor.Fraction);
    }

    private static GameSession MakeDust(GoldSrcMap map, SceneGeometry scene, ImmutableArray<SpawnPoint> spawns, ulong seed)
    {
        var zones = map.TriggerVolumes.Select((entity, index) => (entity, index))
            .Where(t => t.entity.ClassName == "func_bomb_target")
            .Select(t => (Name: t.entity.Properties.GetValueOrDefault("target") switch {
                "tgt_a" => "A", "tgt_b" => "B", _ => throw new InvalidDataException("Unknown bomb target")
            }, t.index)).OrderBy(t => t.Name).ToArray();
        if (!zones.Select(z => z.Name).SequenceEqual(new[] { "A", "B" }))
            throw new InvalidDataException("Expected the two selected target volumes.");
        string? Inside(Vector3 center)
        {
            foreach (var z in zones)
                if (map.InsideTrigger(z.index,center)) return z.Name;
            return null;
        }

        var sites = ImmutableArray.CreateBuilder<SiteTarget>();
        foreach (var zone in zones)
        {
            var candidates=scene.Navigation.Nodes.Where(n => map.InsideTrigger(zone.index,n.Center)).ToArray();
            if (candidates.Length==0) throw new InvalidDataException($"No standing waypoint inside {zone.Name}.");
            var mean=candidates.Aggregate(Vector3.Zero,(sum,n)=>sum+n.Center)/candidates.Length;
            var center=candidates.OrderBy(n=>Vector3.DistanceSquared(n.Center,mean)).ThenBy(n=>n.Id).First().Center;
            sites.Add(new SiteTarget(zone.Name,center));
        }
        var setup = new DemolitionSetup(DustHash,sites.ToImmutable(),Inside,ObjectiveProfile.Standard,CarrierId:1,KitActorIds:[5,7]);
        var rules = ArenaRules.Training with { SpawnAmmo=30, RoundTicks=ObjectiveProfile.Standard.RoundTicks };
        return new GameSession(new(scene,"dust2-demolition-v1",spawns,[],0,rules,setup),seed);
    }
}
