using System.Diagnostics;
using System.Text.Json;
using LineCs.Contracts;
using LineCs.GameCore;

var profiles = new (string Name, Func<long,long,InputCommand> Input)[]
{
    ("idle", (_, _) => default),
    ("forty-forward-hold-fire", (_, age) => new(Buttons.Fire | (age < 40 ? Buttons.Forward : 0), 0, 0)),
    ("walk-turn-shoot", (tick, _) => new(Buttons.Forward | Buttons.Fire | (tick % 110 < 30 ? Buttons.Right : 0),
        .008f * MathF.Sin(tick * .023f), 0)),
    ("forward-then-look", (_, age) => new(age < 65 ? Buttons.Forward : 0, age >= 65 ? .03f : 0, 0))
};
var results = profiles.Select(p => Observe(p.Name, p.Input)).ToArray();
if (args.SequenceEqual(["--json"]))
    Console.WriteLine(JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
else
    foreach (var r in results)
        Console.WriteLine($"PASS {r.InputProfile}: {r.CompletedRounds} rounds in {r.Ticks} ticks; first local death {r.FirstDeathTick}, first restart {r.FirstRestartTick}, longest unchanged dead pose {r.LongestDeadToRestartTicks} ticks");

static Report Observe(string name, Func<long,long,InputCommand> input)
{
    const int targetRounds = 100;
    var watch = Stopwatch.StartNew();
    var game = TrainingArena.Create(); // The unselected LineCsPlay entry point uses this exact default.
    var previous = game.Snapshot;
    var counts = new SortedDictionary<string, int>();
    long start = 0, end = 0, death = -1, firstDeath = -1, firstEnd = -1, firstRestart = -1;
    long staticTicks = 0, longestStatic = 0, maxDead = 0;
    string firstWinner = "";
    int wins = 0, deaths = 0;
    bool deadPoseUnchanged = true;
    while (previous.Round <= targetRounds)
    {
        var s = game.Step(input(previous.Tick, previous.Tick - start));
        if (s.Tick != previous.Tick + 1 || s.Tick - start > (long)game.Definition.Rules.RoundTicks + game.Definition.Rules.IntermissionTicks + 1)
            throw new Exception($"Training simulation stalled in {name} at tick {s.Tick}");
        if (previous.Round == s.Round && previous.Actors[0].Health <= 0)
            deadPoseUnchanged &= previous.Actors[0] == s.Actors[0] && previous.Pitch == s.Pitch;
        // Off-screen actors are included. This detects unchanged simulation output, independently of Rhino drawing.
        var sameLiveState = s.Phase == "live" && previous.Phase == "live" && previous.Round == s.Round
            && s.Actors.SequenceEqual(previous.Actors) && s.Items.SequenceEqual(previous.Items)
            && s.Ammo == previous.Ammo && s.Pitch == previous.Pitch;
        staticTicks = sameLiveState ? staticTicks + 1 : 0;
        longestStatic = Math.Max(longestStatic, staticTicks);
        foreach (var e in game.LastEvents)
        {
            counts[e.Kind] = counts.GetValueOrDefault(e.Kind) + 1;
            switch (e.Kind)
            {
                case "eliminated" when e.ActorId == s.LocalActorId:
                    death = s.Tick;
                    if (s.Round == 1) firstDeath = death;
                    deaths++;
                    break;
                case "round-end":
                    if (end != 0 || s.Outcome is not ("T" or "CT"))
                        throw new Exception($"Duplicate or non-elimination result at {s.Tick} in {name}");
                    end = s.Tick;
                    wins++;
                    if (s.Round == 1) { firstEnd = end; firstWinner = s.Outcome; }
                    break;
                case "round-start":
                    if (end <= start || s.Tick - end != game.Definition.Rules.IntermissionTicks || s.Actors[0].Health <= 0)
                        throw new Exception($"Round restarted with stale state in {name} at {s.Tick}");
                    if (death >= 0) maxDead = Math.Max(maxDead, s.Tick - death);
                    if (s.Round == 2) firstRestart = s.Tick;
                    start = s.Tick;
                    death = -1;
                    end = 0;
                    break;
            }
        }
        previous = s;
    }
    if (wins != targetRounds || counts.GetValueOrDefault("round-start") != targetRounds)
        throw new Exception($"Missing results or restarts in {name}");
    return new(name,game.Seed,wins,previous.Tick,firstDeath,firstEnd,firstWinner,firstRestart,deaths,maxDead,
        deadPoseUnchanged,longestStatic,counts,Math.Round(watch.Elapsed.TotalMilliseconds,3));
}

sealed record Report(string InputProfile, ulong Seed, int CompletedRounds, long Ticks, long FirstDeathTick,
    long FirstResultTick, string FirstResult, long FirstRestartTick, int LocalDeaths, long LongestDeadToRestartTicks,
    bool CorePoseUnchangedWhileDead, long LongestUnchangedLiveSnapshotTicks, SortedDictionary<string,int> Events, double ExecutionMs);
