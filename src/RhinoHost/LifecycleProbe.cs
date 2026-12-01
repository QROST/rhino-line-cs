using System.Numerics;
using LineCs.Contracts;
using LineCs.GameCore;
using Rhino;
using Rhino.Geometry;

namespace LineCs.RhinoHost;

internal static class LifecycleProbe
{
    private sealed class FaultWorld(ICollision real) : ICollision
    {
        internal bool Armed, Threw;
        public Trace TraceRay(Vector3 start, Vector3 end) => real.TraceRay(start, end);
        public Trace TraceHull(Vector3 start, Vector3 end, Stance posture)
        {
            if (!Armed) return real.TraceHull(start, end, posture);
            Threw = true;
            throw new InvalidOperationException("synthetic collision-backend failure");
        }
    }

    internal static Dictionary<string, bool> Check(RhinoDoc original, string request)
    {
        var result = new Dictionary<string, bool>();
        var camera = original.Views.ActiveView.ActiveViewport.CameraLocation;
        var definition = TrainingArena.CreateDefinition();
        var failing = new FaultWorld(definition.Scene.Collision);
        var fixture = definition with { Scene = definition.Scene with { Collision = failing } };
        using (var fault = PlaySession.Start(original, new GameSession(fixture, 1)))
        {
            failing.Armed = true;
            PlayProbe.Pump(.20);
            result["exceptionReleasedInput"] = failing.Threw && PlaySession.Current == null && MacInput.Status() == 0;
            result["exceptionRestoredCamera"] = camera.DistanceTo(original.Views.ActiveView.ActiveViewport.CameraLocation) < 1e-5;
        }

        // A malformed synthetic presentation must unwind a just-reacquired
        // capture within Resume itself, before any later timer pulse can run.
        var badSnapshot = TrainingArena.Create();
        using (var resumed = PlaySession.Start(original, badSnapshot))
        {
            MacInput.End();
            PlayProbe.Pump(.15);
            bool wasPaused = resumed.Paused;
            var snapshot = badSnapshot.Snapshot with { LocalActorId = int.MaxValue };
            typeof(GameSession).GetProperty(nameof(GameSession.Snapshot))!.SetValue(badSnapshot, snapshot);
            bool accepted = resumed.Resume(original);
            result["resumeFailureReleasedInput"] = wasPaused && !accepted && PlaySession.Current == null &&
                MacInput.Status() == 0;
            result["resumeFailureRestoredCamera"] = camera.DistanceTo(original.Views.ActiveView.ActiveViewport.CameraLocation) < 1e-5;
        }

        // A second disposable document proves successful modeling and real close callbacks.
        // All operations here require the exact copy owned by this runner.
        string copyPath = Path.Combine(request, "modeling.3dm");
        File.Copy(Path.Combine(request, "probe.3dm"), copyPath);
        var scratch = RhinoDoc.Open(copyPath, out var open);
        if (open || scratch == null || !String.Equals(Path.GetFullPath(scratch.Path), copyPath, StringComparison.Ordinal)
            || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != scratch.RuntimeSerialNumber)
            throw new InvalidOperationException("Could not select second disposable document");
        uint serial = scratch.RuntimeSerialNumber;
        var exitEye = scratch.Views.ActiveView.ActiveViewport.CameraLocation;
        using (PlaySession.Start(scratch)) PlayProbe.Pump(.10);
        var point = new Point3d(7, 11, 13);
        var id = scratch.Objects.AddPoint(point);
        bool created = id != Guid.Empty && scratch.Objects.FindId(id)?.Geometry is Rhino.Geometry.Point p &&
            p.Location.DistanceTo(point) < 1e-7;
        result["modelingAfterExit"] = created && scratch.Objects.Delete(id, true) && scratch.Objects.Count == 0 &&
            exitEye.DistanceTo(scratch.Views.ActiveView.ActiveViewport.CameraLocation) < 1e-5;
        // Only our sacrificial empty copy has been changed, so it can close without saving.
        scratch.Modified = false;
        using (var closing = PlaySession.Start(scratch))
        {
            PlayProbe.Pump(.08);
            if (RhinoDoc.ActiveDoc?.RuntimeSerialNumber != serial)
                throw new InvalidOperationException("Refusing to close a different window");
            bool requested = RhinoApp.RunScript(serial, "_-Close", false);
            PlayProbe.Pump(.22);
            result["documentCloseReleasedSession"] = requested && RhinoDoc.FromRuntimeSerialNumber(serial) == null &&
                PlaySession.Current == null && MacInput.Status() == 0;
        }
        result["originalStillAvailable"] = RhinoDoc.FromRuntimeSerialNumber(original.RuntimeSerialNumber) != null &&
            original.Objects.Count == 0 && !original.Modified;
        return result;
    }
}
