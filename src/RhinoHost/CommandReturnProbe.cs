using System.Diagnostics;
using System.Runtime.InteropServices;
using LineCs.Contracts;
using Rhino;
using Rhino.Commands;
using Rhino.Display;
using Rhino.Geometry;

namespace LineCs.RhinoHost;

// One dedicated fixture document. The observer never pumps events or requests a
// redraw during the samples: a stalled game's counters must stay stalled.
internal sealed class CommandReturnProbe
{
    private enum Stage { Prepare, Start, AwaitPlayEnd, Observe, AwaitStopEnd, Finish }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void LocalEvent(int kind, int a, int b);
    private sealed record Sample(long Ms, long Tick, long Draws, int Round, string Phase,
        int Pickups, int Shots, int Eliminations, bool Paused, Guid Mode, double X, double Y, double Z,
        int LocalActor, int LocalHealth, int CameraActor, int CameraActorHealth, double CameraEyeError, string Status);

    private readonly RhinoDoc doc;
    private readonly RhinoView view;
    private readonly Guid viewportId;
    private readonly string request;
    private readonly DisplayModeDescription originalMode;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly List<Sample> samples = new();
    private readonly Dictionary<string,bool> checks = new();
    private readonly int objects;
    private readonly bool modified;
    private Camera? initial;
    private Result? playResult, stopResult;
    private Stage stage;
    private bool busy, finished;
    private long stageStart, lastSample;
    private nint library;
    private LocalEvent? send;
    private string? error;
    private FramePixels? pixels;
    private int? observedDeathRound;
    private Guid startingMode, restoredMode;
    internal static object? Receipt { get; private set; }

    private sealed record Camera(Point3d Eye, Point3d Target, Vector3d Up, Vector3d Direction,
        double Lens, bool Parallel, bool Grid, bool Axes, bool WorldAxes)
    {
        internal static Camera Read(RhinoViewport vp) => new(vp.CameraLocation,vp.CameraTarget,vp.CameraUp,
            vp.CameraDirection,vp.Camera35mmLensLength,vp.IsParallelProjection,vp.ConstructionGridVisible,
            vp.ConstructionAxesVisible,vp.WorldAxesVisible);
        internal bool Matches(Camera c) => Eye.DistanceTo(c.Eye)<1e-5 && Target.DistanceTo(c.Target)<1e-5 &&
            (Up-c.Up).Length<1e-5 && (Direction-c.Direction).Length<1e-5 && Math.Abs(Lens-c.Lens)<1e-4 &&
            Parallel==c.Parallel && Grid==c.Grid && Axes==c.Axes && WorldAxes==c.WorldAxes;
    }

    private CommandReturnProbe(RhinoDoc document, string directory)
    {
        doc=document;
        request=directory;
        view=doc.Views.ActiveView ?? throw new InvalidOperationException("Missing active model view.");
        viewportId=view.ActiveViewport.Id;
        originalMode=view.ActiveViewport.DisplayMode;
        objects=doc.Objects.Count;
        modified=doc.Modified;
    }

    internal static void Arm(RhinoDoc doc,string directory)
    {
        var probe=new CommandReturnProbe(doc,directory);
        Command.EndCommand+=probe.OnCommandEnd;
        RhinoApp.Idle+=probe.OnIdle;
        probe.Log("armed for ordinary command-line idle");
    }

    private void Log(string text) => File.AppendAllText(Path.Combine(request,"stage.txt"),
        $"command-return {clock.ElapsedMilliseconds}ms {text}\n");

    private void OnCommandEnd(object? sender,CommandEventArgs e)
    {
        if (e.DocumentRuntimeSerialNumber!=doc.RuntimeSerialNumber) return;
        if (stage==Stage.AwaitPlayEnd && e.CommandEnglishName=="LineCsPlay")
        {
            playResult=e.CommandResult;
            stageStart=lastSample=clock.ElapsedMilliseconds;
            stage=Stage.Observe;
            Log("EndCommand LineCsPlay "+playResult);
        }
        else if (stage==Stage.AwaitStopEnd && e.CommandEnglishName=="LineCsStop")
        {
            stopResult=e.CommandResult;
            stage=Stage.Finish;
            Log("EndCommand LineCsStop "+stopResult);
        }
    }

    private void CommandRequest(string name,Stage waiting)
    {
        stage=waiting;
        stageStart=clock.ElapsedMilliseconds;
        Log("requested "+name);
        if (!RhinoApp.RunScript(doc.RuntimeSerialNumber,"_"+name,false))
            throw new InvalidOperationException("Could not schedule "+name);
    }

    private void OnIdle(object? sender,EventArgs args)
    {
        if (busy || RhinoApp.InCommand!=0) return;
        busy=true;
        try
        {
            if (doc.Views.ActiveView?.ActiveViewport.Id!=viewportId)
                throw new InvalidOperationException("Dedicated document lost its original active viewport.");
            var vp=view.ActiveViewport;
            switch (stage)
            {
                case Stage.Prepare:
                    library=NativeLibrary.Load(Path.Combine(request,"liblinecstestevents.dylib"));
                    send=Marshal.GetDelegateForFunctionPointer<LocalEvent>(NativeLibrary.GetExport(library,"linecs_test_event"));
                    send(7,0,0);
                    vp.DisplayMode=DisplayModeDescription.GetDisplayMode(DisplayModeDescription.ShadedId);
                    view.Redraw();
                    startingMode=vp.DisplayMode.Id;
                    initial=Camera.Read(vp);
                    stageStart=clock.ElapsedMilliseconds;
                    stage=Stage.Start;
                    break;
                case Stage.Start when clock.ElapsedMilliseconds-stageStart>=350:
                    CommandRequest("LineCsPlay",Stage.AwaitPlayEnd);
                    break;
                case Stage.Observe when clock.ElapsedMilliseconds-lastSample>=280:
                    if (PlaySession.Current is not { } session) throw new InvalidOperationException("Play command left no live session.");
                    var s=session.Snapshot;
                    var local=s.Actors[s.LocalActorId];
                    var player=local.Center;
                    var camera=s.Actors.FirstOrDefault(a=>a.Id==session.CameraActorId);
                    var eye=new Point3d(camera.Center.X,camera.Center.Y,camera.Center.Z+
                        (camera.Posture==Stance.Crouch ? 10 : 22));
                    lastSample=clock.ElapsedMilliseconds;
                    samples.Add(new(lastSample,s.Tick,session.ScenePasses,s.Round,s.Phase,
                        session.Pickups,session.Shots,session.Eliminations,session.Paused,vp.DisplayMode.Id,
                        player.X,player.Y,player.Z,local.Id,local.Health,session.CameraActorId,camera.Health,
                        eye.DistanceTo(vp.CameraLocation),session.StatusText));
                    Log($"sample {samples.Count} tick {s.Tick} draw {session.ScenePasses} paused {session.Paused}");
                    if (samples.Count==1) send!(0,13,0);
                    if (samples.Count==2) send!(1,13,0);
                    if (local.Health<=0 && camera.Id!=local.Id && camera.Health>0) observedDeathRound ??= s.Round;
                    if ((observedDeathRound is int deadRound && s.Round>deadRound && local.Health>0 && samples.Count>=8)
                        || clock.ElapsedMilliseconds-stageStart>=45000)
                    {
                        // Any CaptureToBitmap redraw happens after the final natural draw sample.
                        pixels=FramePixels.Capture(view,Path.Combine(request,"render.png"),session.VisibleLineBatches,false);
                        CommandRequest("LineCsStop",Stage.AwaitStopEnd);
                    }
                    break;
                case Stage.AwaitPlayEnd or Stage.AwaitStopEnd when clock.ElapsedMilliseconds-stageStart>10000:
                    throw new TimeoutException("Rhino did not report command completion: "+stage);
                case Stage.Finish:
                    Finish();
                    break;
            }
        }
        catch (Exception e)
        {
            error=e.GetType().Name+": "+e.Message;
            Log(error);
            if (finished)
            {
                File.WriteAllText(Path.Combine(request,"error.txt"),error);
                return;
            }
            try { if (PlaySession.Current is not null) PlaySession.Current.Dispose(); }
            finally { Finish(); }
        }
        finally { busy=false; }
    }

    private static double XY(Sample a,Sample b) => Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2));

    private void Finish()
    {
        finished=true;
        RhinoApp.Idle-=OnIdle;
        Command.EndCommand-=OnCommandEnd;
        var vp=view.ActiveViewport;
        restoredMode=vp.DisplayMode.Id;
        checks["playReturned"]=playResult==Result.Success;
        checks["stopReturned"]=stopResult==Result.Success && PlaySession.Current is null;
        checks["naturalProgress"]=samples.Count>=8 && samples.All(s=>!s.Paused) &&
            samples[^1].Ms-samples[0].Ms>=1700 &&
            samples.Take(samples.Count-3).Zip(samples.Skip(3)).All(p=>p.Second.Tick>p.First.Tick && p.Second.Draws>p.First.Draws);
        checks["downMoved"]=samples.Count>=4 && XY(samples[0],samples[1])>2;
        checks["upStopped"]=samples.Count>=4 && XY(samples[2],samples[3])<.02;
        checks["spectator"]=samples.Any(s=>s.LocalHealth==0 && s.CameraActor!=s.LocalActor && s.CameraActorHealth>0 &&
            s.CameraEyeError<1 && s.Status.Contains("Watching",StringComparison.OrdinalIgnoreCase));
        checks["roundReturned"]=observedDeathRound is int dead && samples.Any(s=>s.Round>dead && s.LocalHealth>0 &&
            s.CameraActor==s.LocalActor && s.CameraEyeError<1);
        checks["roundCountdown"]=samples.Any(s=>s.Status.Contains("Next round in",StringComparison.OrdinalIgnoreCase));
        checks["gameplayChanged"]=samples.Count>=8 && (samples[^1].Shots>samples[0].Shots ||
            samples[^1].Pickups>samples[0].Pickups || samples[^1].Round!=samples[0].Round ||
            samples[^1].Phase!=samples[0].Phase || samples[^1].Eliminations>samples[0].Eliminations);
        checks["wireframe"]=startingMode==DisplayModeDescription.ShadedId && samples.Count>=8 &&
            samples.All(s=>s.Mode==DisplayModeDescription.WireframeId);
        checks["modeRestored"]=restoredMode==startingMode;
        checks["cameraRestored"]=initial?.Matches(Camera.Read(vp))==true;
        checks["documentRestored"]=doc.Objects.Count==objects && doc.Modified==modified && vp.Id==viewportId;
        checks["playerViewport"]=pixels?.Passed==true;
        Receipt=new { passed=error is null && checks.Values.All(ok=>ok), error, checks, samples, pixels,
            playResult=playResult?.ToString(), stopResult=stopResult?.ToString(), startingMode, restoredMode,
            expectedWireframe=DisplayModeDescription.WireframeId, viewport=viewportId, observation="RhinoApp.Idle outside commands" };
        try { vp.DisplayMode=originalMode; view.Redraw(); }
        finally { if (library!=0) NativeLibrary.Free(library); }
        if (!RhinoApp.RunScript(doc.RuntimeSerialNumber,"_LineCsHostProbe",false))
            throw new InvalidOperationException("Could not schedule final build receipt.");
    }
}
