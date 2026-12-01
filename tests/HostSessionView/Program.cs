using LineCs.Contracts;
using LineCs.GameCore;
using LineCs.RhinoHost;

var game = TrainingArena.Create();
long death = 0, firstCountdown = 0, restartTick = 0, respawn = 0;
bool followedLivingTeammate = false;
HashSet<string> countdowns = [];
while (game.Snapshot.Round == 1 && game.Snapshot.Tick < 6_000)
{
    var frame = game.Step(default);
    foreach (var ev in game.LastEvents)
        if (ev.Kind == "round-end") restartTick = frame.Tick + game.Definition.Rules.IntermissionTicks;
    var view = SessionView.Select(frame, restartTick, FixedTickClock.TicksPerSecond);
    var local = frame.Actors.Single(a => a.Id == frame.LocalActorId);
    var liveAlly = frame.Actors.Any(a => a.Team == local.Team && a.Health > 0);
    if (local.Health > 0)
    {
        Require(view.Actor.Id == local.Id && view.Pitch == frame.Pitch, "live player must own their camera");
        if (frame.Round == 2) respawn = frame.Tick;
    }
    else if (frame.Phase == "live")
    {
        if (death == 0) death = frame.Tick;
        Require(view.Status.Contains("Eliminated"), "elimination must be explained");
        Require(view.Actor.Health > 0 && view.Actor.Id != local.Id, "view must follow a living actor");
        if (liveAlly)
        {
            Require(view.Actor.Team == local.Team, "prefer a live teammate");
            followedLivingTeammate = true;
        }
    }
    if (frame.Outcome.Length > 0)
    {
        if (firstCountdown == 0) firstCountdown = frame.Tick;
        countdowns.Add(view.Status);
        long seconds = (restartTick - frame.Tick + 59) / 60;
        Require(view.Status.Contains(frame.Outcome) && view.Status.EndsWith($"Next round in {seconds}s"),
            "show the winning team and the current transition countdown");
    }
}
Require(death > 0 && followedLivingTeammate && firstCountdown > death && respawn == restartTick &&
        countdowns.Count == 3, "default arena must traverse death, spectating, countdown and respawn");
Console.WriteLine($"PASS default Grid Yard: death tick {death}, countdown {firstCountdown}, player control {respawn}.");

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
