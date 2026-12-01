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

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint WindowInfo();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PanelStatus();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PanelEnd();

    private static void CheckPanelInput(nint library, LocalEvent send, RhinoDoc doc, PlaySession game,
        IDictionary<string, bool> checks, IDictionary<string, object> diagnostics)
    {
        var begin = Marshal.GetDelegateForFunctionPointer<PanelStatus>(NativeLibrary.GetExport(library,"linecs_test_panel_begin"));
        var status = Marshal.GetDelegateForFunctionPointer<PanelStatus>(NativeLibrary.GetExport(library,"linecs_test_panel_status"));
        var end = Marshal.GetDelegateForFunctionPointer<PanelEnd>(NativeLibrary.GetExport(library,"linecs_test_panel_end"));
        try
        {
            if (begin() != 1) throw new InvalidOperationException("Could not set up a non-key test panel.");
            var tick = game.Snapshot.Tick;
            send(8,0,0);
            Pump(.15);
            diagnostics["panelMove"] = new { deliveryMask=status(), tick, afterTick=game.Snapshot.Tick, game.StatusText };
            checks["otherWindowPassiveMove"] = status()==1 && !game.Paused && game.Snapshot.Tick>tick;
            foreach (var (kind, expectedMask, name) in new[] {(9,3,"drag"), (10,7,"down"), (11,15,"up")})
            {
                send(0,13,0);
                send(3,0,0);
                Pump(.06);
                var held = Buttons.Forward | Buttons.Fire;
                bool primed = (MacInput.Consume().Held & held)==held;
                send(kind,0,0);
                Pump(.12);
                tick = game.Snapshot.Tick;
                Pump(.09);
                diagnostics["panel_"+name] = new { primed, deliveryMask=status(), expectedMask,
                    game.Paused, game.StatusText, tick, afterTick=game.Snapshot.Tick };
                checks["otherWindowPause_"+name] = primed && status()==expectedMask &&
                    game.Paused && game.Snapshot.Tick==tick && MacInput.Status()==0 &&
                    game.StatusText.Contains("another window received input",StringComparison.Ordinal);
                bool resumed = game.Resume(doc);
                Pump(.09);
                checks["otherWindowClear_"+name] = resumed && !game.Paused && game.Snapshot.Tick>tick &&
                    MacInput.Consume().Held==Buttons.None;
            }
        }
        finally { end(); }
    }

    internal static void Pump(double seconds)
    {
        long start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start).TotalSeconds < seconds)
        {
            RhinoApp.Wait();
            Thread.Sleep(3);
        }
    }

    internal static object Measure(RhinoDoc doc, string request)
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
        long elapsedStart = Stopwatch.GetTimestamp();
        nint library = 0;
        try
        {
            library = NativeLibrary.Load(Path.Combine(request, "liblinecstestevents.dylib"));
            var send = Marshal.GetDelegateForFunctionPointer<LocalEvent>(
                NativeLibrary.GetExport(library, "linecs_test_event"));
            send(7, 0, 0);
            Pump(.25);
            var info = Marshal.GetDelegateForFunctionPointer<WindowInfo>(NativeLibrary.GetExport(library, "linecs_test_window_info"));
            diagnostics["testWindow"] = Marshal.PtrToStringUTF8(info()) ?? "unknown";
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
            var pixels = FramePixels.Capture(view, Path.Combine(request, "render.png"), s.VisibleLineBatches, false);
            diagnostics["framePixels"] = pixels;
            checks["playerViewport"] = pixels.Passed;
            diagnostics["tick"] = s.Snapshot.Tick;
            diagnostics["sceneCallbacks"] = s.ScenePasses;
            diagnostics["droppedSimulationTicks"] = s.DroppedTicks;
            diagnostics["simulationCpuSeconds"] = (double)s.SimulationCpuTicks / Stopwatch.Frequency;
            checks["viewportDraws"] = s.ScenePasses > 0;
            CheckPanelInput(library,send,doc,s,checks,diagnostics);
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
            foreach (var check in LifecycleProbe.Check(doc, request)) checks[check.Key] = check.Value;
        }
        catch (Exception e) { diagnostics["error"] = e.GetType().Name + ": " + e.Message; }
        finally
        {
            PlaySession.Current?.Dispose();
            if (library != 0) NativeLibrary.Free(library);
        }
        return new { passed = checks.Count >= 14 && checks.Values.All(v => v) && !diagnostics.ContainsKey("error"),
            checks, diagnostics, passes, elapsedSeconds = Stopwatch.GetElapsedTime(elapsedStart).TotalSeconds,
            fixture = "Grid Yard (synthetic)", input = "in-process Cocoa event queue; simulated focus/menu notifications",
            physicalKeyboardAndMouse = "unverified", actualPresentedFrameIntervals = "unknown", gpuTime = "unknown" };
    }
}
