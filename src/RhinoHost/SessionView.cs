using LineCs.Contracts;

namespace LineCs.RhinoHost;

internal readonly record struct SessionView(ActorView Actor, float Pitch, string Status)
{
    public static SessionView Select(RenderSnapshot frame, long nextRoundTick, int ticksPerSecond)
    {
        var player = frame.Actors.First(a => a.Id == frame.LocalActorId);
        var actor = player;
        if (player.Health <= 0)
        {
            // Actors are in stable roster order, so the view stays with one
            // survivor until they fall or the next round returns control.
            foreach (var candidate in frame.Actors)
            {
                if (candidate.Health <= 0) continue;
                if (actor.Health <= 0) actor = candidate;
                if (candidate.Team == player.Team) { actor = candidate; break; }
            }
        }
        string status = "";
        if (frame.Outcome.Length != 0)
        {
            var seconds = Math.Max(0, (nextRoundTick - frame.Tick + ticksPerSecond - 1) / ticksPerSecond);
            var winner = frame.Outcome == "draw" ? "Draw" : $"{frame.Outcome} win";
            status = $"{winner}  |  Next round in {seconds}s";
        }
        else if (player.Health <= 0)
        {
            status = actor.Health > 0
                ? $"Eliminated  |  Watching {actor.Team} #{actor.Id + 1}  |  Respawn next round"
                : "Eliminated  |  Respawn next round";
        }
        return new(actor, actor.Id == player.Id ? frame.Pitch : 0, status);
    }
}
