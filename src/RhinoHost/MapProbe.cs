using System.Diagnostics;
using LineCs.MapScenarios;
using System.Runtime.InteropServices;
using LineCs.MapPlay;
using Rhino;
using Rhino.Commands;

namespace LineCs.RhinoHost;

internal static class MapProbe
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void LocalEvent(int kind, int a, int b);

    internal static object Measure(RhinoDoc doc, string request, string scene)
    {
        var checks = new Dictionary<string, bool>();
        var rounds = new List<object>();
        var view = doc.Views.ActiveView!;
        var original = view.ActiveViewport.CameraLocation;
        var originalTarget = view.ActiveViewport.CameraTarget;
        var baseline = doc.Objects.Count;
        string? error = null;
        long started = Stopwatch.GetTimestamp();
        nint library = 0;
        try
        {
            library = NativeLibrary.Load(Path.Combine(request, "liblinecstestevents.dylib"));
            var send = Marshal.GetDelegateForFunctionPointer<LocalEvent>(NativeLibrary.GetExport(library, "linecs_test_event"));
            send(7, 0, 0);
            PlayProbe.Pump(.25);
            string[] maps = scene == "iceworld" || scene == "soak" ? [SelectedMaps.Iceworld] :
                [SelectedMaps.Iceworld, SelectedMaps.Dust2];
            foreach (var key in maps)
            {
                string command = key == SelectedMaps.Iceworld ? "_LineCsIceworld" : "_LineCsDust2";
                if (!RhinoApp.RunScript(doc.RuntimeSerialNumber, command, false) ||
                    PlaySession.Current is not { } session || session.Map.Name != key)
                    throw new InvalidOperationException("Could not open " + key);
                var utc = DateTime.UtcNow;
                var begin = Stopwatch.GetTimestamp();
                var initial = session.Snapshot;
                string firstHud = initial.ObjectiveHud;
                FramePixels? playerShot = null;
                if (scene == "iceworld") send(0, 13, 0);
                PlayProbe.Pump(.08);
                var pixels = FramePixels.Capture(view, Path.Combine(request, key + ".png"),
                    session.VisibleLineBatches, firstHud.Length > 0);
                PlayProbe.Pump(.12);
                var later = FramePixels.Capture(view, Path.Combine(request, key + "-later.png"),
                    session.VisibleLineBatches, firstHud.Length > 0);
                if (scene == "iceworld")
                {
                    while (session.Snapshot.Ammo == 0 && session.Snapshot.Tick < 65 &&
                           Stopwatch.GetElapsedTime(begin).TotalSeconds < 6 && !session.Paused)
                        PlayProbe.Pump(.015);
                    send(1, 13, 0);
                    int clip = session.Snapshot.Ammo;
                    send(3, 0, 0);
                    while (session.Snapshot.Ammo == clip && Stopwatch.GetElapsedTime(begin).TotalSeconds < 8 &&
                           !session.Paused) PlayProbe.Pump(.01);
                    send(4, 0, 0);
                    bool fired = session.Snapshot.RecentShots.Any(s => s.ShooterId == session.Snapshot.LocalActorId);
                    playerShot = FramePixels.Capture(view, Path.Combine(request, key + "-shot.png"),
                        session.VisibleLineBatches, false);
                    checks["openingPickupAndFire"] = clip > 0 && fired && playerShot.TracerPixels > 2;
                }
                view.ActiveViewport.GetFrustum(out _, out _, out _, out _, out var nearPlane, out var farPlane);
                var camera = new { location = view.ActiveViewport.CameraLocation.ToString(),
                    direction = view.ActiveViewport.CameraDirection.ToString(), nearPlane, farPlane };
                var cases = key == SelectedMaps.Dust2 ? Dust2Scenarios.Run(session.Definition) : null;
                var standardRounds = cases == null ? null : new[] {
                    Dust2Scenarios.ObserveOrdinary(session.Definition, 1), Dust2Scenarios.ObserveOrdinary(session.Definition, 22) };
                File.WriteAllText(Path.Combine(request, "playing.txt"),
                    $"{key} pid={Environment.ProcessId} doc={doc.RuntimeSerialNumber} viewport={view.ActiveViewport.Id} viewportSize={view.ActiveViewport.Size.Width}x{view.ActiveViewport.Size.Height}");
                checks[key + "-visible"] = pixels.Passed && later.Passed;
                if (cases != null) checks["dust2-cases"] = cases.Passed;
                bool isSoak = scene == "soak";
                var limit = isSoak ? TimeSpan.FromMinutes(30) : TimeSpan.FromMinutes(4);
                long nextSample = 30;
                long lastTick = session.Snapshot.Tick;
                var progress = new List<object>();
                while (Stopwatch.GetElapsedTime(begin) < limit && (isSoak || session.Snapshot.Round == 1))
                {
                    if (session.Paused || PlaySession.Current != session)
                        throw new InvalidOperationException("Session paused or closed");
                    PlayProbe.Pump(.12);
                    var at = Stopwatch.GetElapsedTime(begin).TotalSeconds;
                    if (at >= nextSample)
                    {
                        var state = session.Snapshot;
                        if (state.Tick <= lastTick) throw new InvalidOperationException("Simulation stopped advancing");
                        progress.Add(new { seconds = at, tick = state.Tick, round = state.Round, draws = session.ScenePasses });
                        lastTick = state.Tick;
                        nextSample += 30;
                    }
                }
                var elapsed = Stopwatch.GetElapsedTime(begin);
                bool teamWon = session.LastRoundOutcome is "T" or "CT";
                bool concluded = key == SelectedMaps.Iceworld
                    ? session.Pickups > 0 && session.Shots > 0 && session.Eliminations > 0
                    : session.Plants > 0 && session.Defuses + session.Explosions > 0;
                bool finished = session.Snapshot.Round > 1 && teamWon && concluded;
                checks[key] = finished && initial.Actors.Length == 10 && session.ScenePasses > 1 &&
                    (!isSoak || elapsed >= limit);
                rounds.Add(new { map = session.Map, firstHud, camera, pixels, later, playerShot, cases, standardRounds, cpuSubmit = session.CpuMetrics, actors = initial.Actors.Length, start = utc,
                    seconds = elapsed.TotalSeconds, endRound = session.Snapshot.Round, outcome = session.LastRoundOutcome,
                    tick = session.Snapshot.Tick, shots = session.Shots, pickups = session.Pickups, eliminations = session.Eliminations,
                    plants = session.Plants, defuses = session.Defuses, explosions = session.Explosions, progress,
                    drawCallbacks = session.ScenePasses, droppedSimulationTicks = session.DroppedTicks,
                    simulationCpuSeconds = (double)session.SimulationCpuTicks / Stopwatch.Frequency,
                    actualPresentedIntervals = "unknown", gpuTime = "unknown" });
            }
        }
        catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
        finally
        {
            PlaySession.Current?.Dispose();
            if (library != 0) NativeLibrary.Free(library);
            checks["restored"] = original.DistanceTo(view.ActiveViewport.CameraLocation) < 1e-5 &&
                originalTarget.DistanceTo(view.ActiveViewport.CameraTarget) < 1e-5 && doc.Objects.Count == baseline && !doc.Modified;
        }
        return new { passed = error == null && rounds.Count > 0 && checks.Values.All(v => v), error, checks, rounds,
            elapsedSeconds = Stopwatch.GetElapsedTime(started).TotalSeconds };
    }
}
