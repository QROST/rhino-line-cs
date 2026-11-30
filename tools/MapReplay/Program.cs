using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.MapPlay;

if (args.Length < 3 || args.Length > 5 || args[0] is not ("record" or "verify"))
{
    Console.Error.WriteLine("MapReplay record <fy_iceworld|de_dust2> <bsp> [seed] [output-directory]");
    Console.Error.WriteLine("MapReplay verify <map-key> <bsp> <tape> [expected-tape-sha256]");
    return 2;
}
var elapsed = Stopwatch.StartNew();
string mode = args[0], key = args[1], bsp = args[2];
try
{
    ReplayTape tape;
    string file;
    object? observed = null;
    if (mode == "record")
    {
        ulong seed = args.Length > 3 ? ulong.Parse(args[3],CultureInfo.InvariantCulture) : 22;
        var game = SelectedMaps.Load(bsp,key,seed);
        long endTick = 0;
        string? winner = null, result = null;
        var counts = new SortedDictionary<string,int>();
        IEnumerable<InputCommand> FullRound()
        {
            var limit = (long)game.Definition.Rules.RoundTicks + (game.Definition.Demolition?.Profile.FuseTicks ?? 0)
                + game.Definition.Rules.IntermissionTicks + 2;
            while (game.Snapshot.Round == 1 && game.Snapshot.Tick < limit)
            {
                // The synthetic local player walks for 40 ticks and holds Fire throughout; the other nine use normal bot input.
                yield return new InputCommand(Buttons.Fire | (game.Snapshot.Tick < 40 ? Buttons.Forward : Buttons.None),0,0);
                foreach (var e in game.LastEvents) counts[e.Kind] = counts.GetValueOrDefault(e.Kind)+1;
                if (winner == null && game.Snapshot.Outcome.Length > 0)
                {
                    endTick = game.Snapshot.Tick;
                    winner = game.Snapshot.Outcome;
                    result = game.ObjectiveState?.Result.ToString();
                }
            }
            if (game.Snapshot.Round != 2 || winner == null) throw new InvalidDataException("Round failed to settle and restart within its profile deadline.");
        }
        tape = ReplayTape.Record(game,FullRound());
        var dir = args.Length == 5 ? args[4] : DefaultDirectory();
        Directory.CreateDirectory(dir);
        string temporary = Path.Combine(dir,$".recording-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                tape.Save(output);
                output.Flush(flushToDisk:true);
            }
            string archiveHash = Sha256(temporary);
            file = Path.Combine(dir,$"{key}-{seed}-{archiveHash[..16]}.json");
            try { File.Move(temporary,file); }
            catch (IOException) when (File.Exists(file))
            {
                if (archiveHash != Sha256(file)) throw new IOException("An existing replay occupies the output name with different bytes.");
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        observed = new { input="first 40 ticks Forward+Fire, then Fire", endTick,winner,result,events=counts };
    }
    else
    {
        if (args.Length < 4) throw new ArgumentException("Verify requires the recorded tape file.");
        file = args[3];
    }
    string fileHash;
    long bytes;
    using (var input = File.OpenRead(file))
    {
        bytes = input.Length;
        fileHash = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        if (mode == "verify" && args.Length == 5 && !fileHash.Equals(args[4],StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Serialized replay fingerprint mismatch.");
        input.Position = 0;
        tape = ReplayTape.Read(input);
    }
    // Reload the selected BSP and collision rather than reusing the recording session.
    var selected = SelectedMaps.Load(bsp,key,tape.Seed).Definition;
    var restored = tape.Verify(selected);
    if (restored.Snapshot.Round != 2 || restored.Snapshot.Phase != "live") throw new InvalidDataException("Expected a full round through its first automatic restart.");
    var core = typeof(GameSession).Assembly;
    var receipt = new {
        category="real-map-headless-replay", mode, runtime=RuntimeInformation.FrameworkDescription,
        architecture=RuntimeInformation.ProcessArchitecture.ToString(), map=selected.Scene.Identity,
        collisionSha256=((ICollisionIdentity)selected.Scene.Collision).CollisionSha256,
        simulationVersion=GameSession.SimulationVersion, gameCoreVersion=core.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
        gameCoreSha256=Sha256(core.Location), runnerSha256=Sha256(Assembly.GetExecutingAssembly().Location),
        file=Path.GetFileName(file), fileSha256=fileHash, bytes, tape.Seed,tape.TickRate,
        checkedTicks=tape.Frames.Length,tape.FinalTick,tape.FinalStateSha256,tape.MatchSha256,
        restoredRound=restored.Snapshot.Round, restoredPhase=restored.Snapshot.Phase,
        restoredCarrier=restored.ObjectiveState?.Carrier, recordedRound=observed, elapsedMs=elapsed.Elapsed.TotalMilliseconds
    };
    Console.WriteLine(JsonSerializer.Serialize(receipt,new JsonSerializerOptions { WriteIndented=true }));
    return 0;
}
catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or InvalidOperationException or FormatException or OverflowException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static string Sha256(string path)
{
    using var input = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
}
static string DefaultDirectory()
{
    for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory=directory.Parent)
        if (File.Exists(Path.Combine(directory.FullName,"src","Contracts","Contracts.csproj")))
            return Path.Combine(directory.FullName,".local","replays");
    throw new InvalidOperationException("Pass an output directory when running outside the source tree.");
}
