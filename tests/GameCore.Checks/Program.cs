using System.Collections.Immutable;
using System.Numerics;
using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.Movement;

var tests = new (string Name, Action Test)[]
{
    ("60 ticks per second under uneven host intervals", ClockPartition),
    ("bounded catch-up, dropped ticks and focus reset", ClockStall),
    ("immutable actor snapshots and finite angular input", SnapshotAngles),
    ("persisted input replay and authoritative state digest", ReplayRoundTrip),
    ("replay rejects wrong map, rules and local actor", ReplayBinding),
    ("replay rejects changed, reordered, truncated and foreign-version data", ReplayIntegrity)
};
foreach (var (name, test) in tests)
{
    test();
    Console.WriteLine($"PASS {name}");
}

static MatchDefinition Match()
{
    var scene = new SceneGeometry(new MapIdentity("test-plane", "generated", "fixture-v1", null, null),
        [], [], new BoxWorld([]), new NavGraph([], []));
    return new MatchDefinition(scene, "fixture", [new(Team.T, new Vector3(0, 0, 36), 0),
        new(Team.CT, new Vector3(96, 0, 36), MathF.PI)], []);
}
static void Check(bool condition)
{
    if (!condition) throw new Exception("Check failed.");
}
static void Reject<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}

static void ClockPartition()
{
    int n = 0;
    var clock = new FixedTickClock();
    for (int i = 0; i < 100; i++)
    {
        clock.Advance(TimeSpan.FromMilliseconds(1), () => n++);
        clock.Advance(TimeSpan.FromMilliseconds(9), () => n++);
    }
    Check(n == 60);
}
static void ClockStall()
{
    var clock = new FixedTickClock(3);
    int n = 0;
    var advance = clock.Advance(TimeSpan.FromMilliseconds(1005), () => n++);
    Check(n == 3 && advance == new TickAdvance(3, 57));
    Check(clock.Advance(TimeSpan.FromMilliseconds(10), () => n++).ExecutedTicks == 0);
    clock.Reset();
    Check(clock.Advance(TimeSpan.FromMilliseconds(5), () => n++).ExecutedTicks == 0);
    Check(clock.Advance(TimeSpan.MaxValue, () => n++).ExecutedTicks == 3);
    Reject<ArgumentOutOfRangeException>(() => clock.Advance(TimeSpan.FromTicks(-1), () => {}));
}
static void SnapshotAngles()
{
    var game = new GameSession(Match(), 1);
    var before = game.Snapshot;
    var after = game.Step(new InputCommand(Buttons.Forward | Buttons.Right, 1, 100));
    Check(before.Tick == 0 && before.Actors[0].Yaw == 0 && after.Tick == 1 && after.Actors[0].Yaw == 1);
    Check(after.Pitch > 1.5f && after.Pitch < MathF.PI / 2);
    Reject<ArgumentOutOfRangeException>(() => game.Step(new InputCommand(Buttons.None, float.NaN, 0)));
    Reject<ArgumentOutOfRangeException>(() => game.Step(new InputCommand((Buttons)4096, 0, 0)));
    Check(game.Snapshot == after);
}
static ReplayTape Tape() => ReplayTape.Record(new GameSession(Match(), ulong.MaxValue),
    Enumerable.Range(0, 125).Select(i => new InputCommand(i % 2 == 0 ? Buttons.Left : Buttons.Right,
        i % 10 == 0 ? 0.25f : -0.01f, i % 7 == 0 ? 0.001f : 0)));
static void ReplayRoundTrip()
{
    var tape = Tape();
    using var json = new MemoryStream();
    tape.Save(json);
    json.Position = 0;
    var stored = ReplayTape.Read(json);
    Check(stored.Verify(Match()).Snapshot.Tick == 125 && stored.FinalStateSha256 == Tape().FinalStateSha256);
    var game = new GameSession(Match(), 1);
    Check(ReplayTape.Record(game, []).Verify(Match()).Snapshot.Tick == 0);
    game.Step(default);
    Reject<ArgumentException>(() => ReplayTape.Record(game, []));
}
static void ReplayBinding()
{
    var tape = Tape();
    var m = Match();
    Reject<InvalidDataException>(() => tape.Verify(m with { RulesId = "other" }));
    var obstacle = new BoxWorld([new(new(-20, -20, 0), new(20, 20, 80))]);
    Reject<InvalidDataException>(() => tape.Verify(m with { Scene = m.Scene with { Collision = obstacle } }));
    var unsupported = new GameSession(m with { Scene = m.Scene with { Collision = new EmptyCollision() } }, 5);
    Reject<InvalidDataException>(() => ReplayTape.Record(unsupported, [default]));
    Check(unsupported.Snapshot.Tick == 0);
    Reject<InvalidDataException>(() => tape.Verify(m with { LocalActorId = 1 }));
    Reject<InvalidDataException>(() => tape.Verify(m with { Scene = m.Scene with { Identity = m.Scene.Identity with { Version = "v2" } } }));
}
static void ReplayIntegrity()
{
    var tape = Tape();
    var frames = tape.Frames;
    Reject<InvalidDataException>(() => (tape with { Frames = frames.SetItem(1, frames[1] with { Input = default }) }).Verify(Match()));
    Reject<InvalidDataException>(() => (tape with { Frames = frames.SetItem(0, frames[1]) }).Verify(Match()));
    Reject<InvalidDataException>(() => (tape with { Frames = frames.RemoveAt(frames.Length - 1) }).Verify(Match()));
    Reject<InvalidDataException>(() => (tape with { SimulationVersion = -1 }).Verify(Match()));
    Reject<InvalidDataException>(() => (tape with { Seed = 2 }).Verify(Match()));
}
sealed class EmptyCollision : ICollision
{
    public Trace TraceHull(Vector3 start, Vector3 end, Stance posture) => Trace.Clear;
    public Trace TraceRay(Vector3 start, Vector3 end) => Trace.Clear;
}
