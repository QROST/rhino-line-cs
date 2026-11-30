using System.Diagnostics;
using System.Drawing.Imaging;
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
                if (MapLaunch.Open(doc, key) != Result.Success || PlaySession.Current is not { } session)
                    throw new InvalidOperationException("Could not open " + key);
                var utc = DateTime.UtcNow;
                var begin = Stopwatch.GetTimestamp();
                var initial = session.Snapshot;
                string firstHud = initial.ObjectiveHud;
                using (var bmp = view.CaptureToBitmap(false, false, false))
                    bmp.Save(Path.Combine(request, key + ".png"), ImageFormat.Png);
                bool isSoak = scene == "soak";
                var limit = isSoak ? TimeSpan.FromMinutes(30) : TimeSpan.FromMinutes(4);
                while (Stopwatch.GetElapsedTime(begin) < limit && (isSoak || session.Snapshot.Round == 1))
                {
                    if (session.Paused || PlaySession.Current != session)
                        throw new InvalidOperationException("Session paused or closed");
                    PlayProbe.Pump(.12);
                }
                var elapsed = Stopwatch.GetElapsedTime(begin);
                bool finished = session.Snapshot.Round > 1 && session.LastRoundOutcome.Length > 0;
                checks[key] = finished && initial.Actors.Length == 10 && session.ScenePasses > 1 &&
                    (!isSoak || elapsed >= limit);
                rounds.Add(new { map = session.Map, firstHud, actors = initial.Actors.Length, start = utc,
                    seconds = elapsed.TotalSeconds, endRound = session.Snapshot.Round, outcome = session.LastRoundOutcome,
                    tick = session.Snapshot.Tick, shots = session.Shots, pickups = session.Pickups, eliminations = session.Eliminations,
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
