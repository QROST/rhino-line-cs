using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using LineCs.Contracts;
using Rhino;
using Rhino.DocObjects;

namespace LineCs.RhinoHost;

internal static class PlayProbe
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void LocalEvent(int kind, int a, int b);

    private static void Pump(double seconds)
    {
        long start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start).TotalSeconds < seconds)
        {
            RhinoApp.Wait();
            Thread.Sleep(3);
        }
    }

    internal static object Measure(RhinoDoc doc, string request, bool soak)
    {
        var checks = new Dictionary<string, bool>();
        var diagnostics = new Dictionary<string, object>();
        var view = doc.Views.ActiveView!;
        var vp = view.ActiveViewport;
        var origin = vp.CameraLocation;
        var target = vp.CameraTarget;
        var initialDirection = vp.CameraDirection;
        var initialUp = vp.CameraUp;
        var parallel = vp.IsParallelProjection;
        var grid = vp.ConstructionGridVisible;
        var initialObjects = doc.Objects.Count;
        var originallyModified = doc.Modified;
        var initialLens = vp.Camera35mmLensLength;
        int passes = 0;
        int completedRounds = 0;
        long elapsedStart = Stopwatch.GetTimestamp();
        nint library = 0;
        try
        {
            library = NativeLibrary.Load(Path.Combine(request, "liblinecstestevents.dylib"));
            var send = Marshal.GetDelegateForFunctionPointer<LocalEvent>(
                NativeLibrary.GetExport(library, "linecs_test_event"));
            send(7, 0, 0);
            Pump(.25);
            var s = PlaySession.Start(doc);
            var start = s.Snapshot.Actors[0];
            send(0, 13, 0); // W + D
            send(0, 2, 0);
            Pump(.08);
            send(1, 2, 0);   // Move towards first nearby pickup.
            Pump(.20);
            send(1, 13, 0);
            Pump(.08);
            var player = s.Snapshot.Actors[0];
            diagnostics["motion"] = new[] { player.Center.X - start.Center.X, player.Center.Y - start.Center.Y };
            checks["twoKeyMovement"] = player.Center.X > start.Center.X + 2 && player.Center.Y < start.Center.Y - 2;
            var atRest = player.Center;
            Pump(.07);
            checks["releaseStopsMotion"] = s.Snapshot.Actors[0].Center == atRest && s.Snapshot.Tick > 0;
            send(2, 13, -5);
            Pump(.12);
            diagnostics["angles"] = new[] { s.Snapshot.Actors[0].Yaw, s.Snapshot.Pitch };
            checks["relativeLook"] = Math.Abs(s.Snapshot.Actors[0].Yaw - start.Yaw) > .001 && s.Snapshot.Pitch > 0;
            send(0, 8, 0);
            Pump(.12);
            checks["crouch"] = s.Snapshot.Actors[0].Posture == Stance.Crouch;
            send(1, 8, 0);
            send(0, 49, 0);
            Pump(.1);
            checks["jump"] = s.Snapshot.Actors[0].Center.Z > start.Center.Z + 2;
            send(1, 49, 0);
            var ammo = s.Snapshot.Ammo;
            send(3, 0, 0);
            Pump(.13);
            send(4, 0, 0);
            Pump(.06);
            checks["pickupAndClick"] = ammo > 0 && s.Snapshot.Ammo < ammo;
            diagnostics["ammo"] = new[] { ammo, s.Snapshot.Ammo };
            send(0, 13, 0);
            Pump(.035);
            send(5, 0, 0);
            Pump(.12);
            long frozen = s.Snapshot.Tick;
            Pump(.12);
            checks["menuPause"] = s.Paused && frozen == s.Snapshot.Tick && MacInput.Status() == 0;
            bool resumed = s.Resume(doc);
            var before = s.Snapshot.Actors[0].Center;
            Pump(.12);
            var after = s.Snapshot.Actors[0].Center;
            checks["resumeClearedKeys"] = resumed && s.Snapshot.Tick > frozen &&
                Math.Abs(after.X - before.X) + Math.Abs(after.Y - before.Y) < .02;
            send(6, 0, 0);
            Pump(.12);
            checks["focusPause"] = s.Paused && MacInput.Status() == 0;
            checks["resume"] = s.Resume(doc);
            using (var capture = view.CaptureToBitmap(false, false, false))
                capture.Save(Path.Combine(request, "render.png"), ImageFormat.Png);
            if (soak)
            {
                long startTime = Stopwatch.GetTimestamp();
                while (Stopwatch.GetElapsedTime(startTime).TotalMinutes < 30)
                {
                    if (s.Paused || PlaySession.Current == null) throw new InvalidOperationException("soak interrupted");
                    Pump(.25);
                }
                completedRounds = s.Snapshot.Round - 1;
                checks["thirtyMinutes"] = true;
                checks["completedRound"] = completedRounds >= 1;
                diagnostics["soakSeconds"] = Stopwatch.GetElapsedTime(startTime).TotalSeconds;
            }
            diagnostics["tick"] = s.Snapshot.Tick;
            diagnostics["sceneCallbacks"] = s.ScenePasses;
            diagnostics["droppedSimulationTicks"] = s.DroppedTicks;
            diagnostics["simulationCpuSeconds"] = (double)s.SimulationCpuTicks / Stopwatch.Frequency;
            checks["viewportDraws"] = s.ScenePasses > 0;
            send(0, 53, 0);
            Pump(.12);
            checks["escapeExits"] = PlaySession.Current == null && MacInput.Status() == 0;
            if (PlaySession.Current != null) s.Dispose();
            passes++;
            for (; passes < 20; passes++)
            {
                using var repeat = PlaySession.Start(doc);
                Pump(.035);
            }
            checks["twentySessions"] = passes == 20 && PlaySession.Current == null && MacInput.Status() == 0;
            checks["cameraRestored"] = vp.CameraLocation.DistanceTo(origin) < 1e-5 &&
                vp.CameraTarget.DistanceTo(target) < 1e-5 && (vp.CameraDirection - initialDirection).Length < 1e-5 &&
                (vp.CameraUp - initialUp).Length < 1e-5 && Math.Abs(vp.Camera35mmLensLength - initialLens) < 1e-4 &&
                vp.IsParallelProjection == parallel && vp.ConstructionGridVisible == grid;
            checks["documentRestored"] = doc.Objects.Count == initialObjects && doc.Modified == originallyModified;
        }
        catch (Exception e) { diagnostics["error"] = e.GetType().Name + ": " + e.Message; }
        finally
        {
            PlaySession.Current?.Dispose();
            if (library != 0) NativeLibrary.Free(library);
        }
        return new { passed = checks.Count >= 14 && checks.Values.All(v => v) && !diagnostics.ContainsKey("error"),
            checks, diagnostics, passes, completedRounds, elapsedSeconds = Stopwatch.GetElapsedTime(elapsedStart).TotalSeconds,
            fixture = "Grid Yard (synthetic)", input = "in-process Cocoa event queue; simulated focus/menu notifications",
            physicalKeyboardAndMouse = "unverified", actualPresentedFrameIntervals = "unknown", gpuTime = "unknown" };
    }
}
