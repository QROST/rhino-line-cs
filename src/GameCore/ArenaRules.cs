namespace LineCs.GameCore;

// Synthetic, explicitly versioned gameplay values. Imported maps choose their own profile.
public sealed record ArenaRules(int RoundTicks = 5400, int IntermissionTicks = 150, int ClipSize = 20,
    int ShotDamage = 34, int ShotIntervalTicks = 10, float MoveSpeed = 240, float PickupRadius = 28,
    int BotReactionTicks = 42, int BotShotIntervalTicks = 30, int SpawnAmmo = 0)
{
    public static ArenaRules Training { get; } = new();

    internal void Validate()
    {
        if (RoundTicks <= 0 || IntermissionTicks <= 0 || ClipSize <= 0 || ShotDamage <= 0
            || ShotDamage > 100 || ShotIntervalTicks <= 0 || !float.IsFinite(MoveSpeed) || MoveSpeed <= 0
            || !float.IsFinite(PickupRadius) || PickupRadius <= 0 || BotReactionTicks < 0 || BotShotIntervalTicks <= 0 || SpawnAmmo < 0)
            throw new ArgumentException("Invalid arena rules.");
    }
    internal void Write(BinaryWriter w)
    {
        w.Write(RoundTicks);
        w.Write(IntermissionTicks);
        w.Write(ClipSize);
        w.Write(ShotDamage);
        w.Write(ShotIntervalTicks);
        w.Write(MoveSpeed);
        w.Write(PickupRadius);
        w.Write(BotReactionTicks);
        w.Write(BotShotIntervalTicks);
        w.Write(SpawnAmmo);
    }
}
