using System.Diagnostics;
using System.Runtime.InteropServices;
using UITimer = Eto.Forms.UITimer;
using LineCs.Contracts;
using LineCs.GameCore;
using Rhino;
using Rhino.Commands;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace LineCs.RhinoHost;

internal sealed class PlaySession : IDisposable
{
    internal static PlaySession? Current { get; private set; }
    private readonly RhinoDoc document;
    private readonly RhinoView view;
    private readonly Guid viewportId;
    private readonly uint viewSerial;
    private readonly ViewportInfo saved;
    private readonly Point3d savedTarget;
    private readonly bool grid, axes, worldAxes;
    private ViewportDisplayLease? displayLease;
    private (Point3d Eye, float Yaw, float Pitch)? lastCamera;
    private long captureDeadline, nextRoundTick;
    private string pauseMessage = "";
    private GameAudio? audio;
    private HitRegion lastHit;
    private long hitUntil, hurtUntil;
    private int feedbackRound, shotSounds, footstepSounds, acceptedShotSounds, acceptedFootsteps;
    internal int CameraActorId { get; private set; }
    internal string StatusText { get; private set; } = "";
    private readonly GameSession game;
    private readonly WorldConduit conduit;
    private readonly FixedTickClock clock = new();
    private readonly UITimer timer = new() { Interval = 1.0 / 60 };
    private long previous;
    private bool inPulse, disposed, paused;
    internal RenderSnapshot Snapshot => game.Snapshot;
    internal bool Paused => paused;
    internal MapIdentity Map => game.Definition.Scene.Identity;
    internal MatchDefinition Definition => game.Definition;
    internal object CpuMetrics => new { geometrySeconds = (double)conduit.GeometryCpuTicks / Stopwatch.Frequency,
        hudSeconds = (double)conduit.HudCpuTicks / Stopwatch.Frequency,
        maxGeometryMs = 1000.0 * conduit.MaxGeometryCpuTicks / Stopwatch.Frequency, drawCallbacks = conduit.ScenePasses,
        soundAdapter = audio != null, shotSounds, footstepSounds, acceptedShotSounds, acceptedFootsteps,
        scope = "elapsed wall time in geometry and HUD submission callbacks, includes capture passes" };
    internal int VisibleLineBatches => conduit.LastVisibleLineBatches;
    internal string LastRoundOutcome { get; private set; } = "";
    internal int Eliminations { get; private set; }
    internal int Pickups { get; private set; }
    internal int Shots { get; private set; }
    internal int Plants { get; private set; }
    internal int Defuses { get; private set; }
    internal int Explosions { get; private set; }
    internal long DroppedTicks { get; private set; }
    internal long SimulatedTicks { get; private set; }
    internal long SimulationCpuTicks { get; private set; }
    internal long ScenePasses => conduit.ScenePasses;

    private PlaySession(RhinoDoc document, GameSession? selectedGame)
    {
        this.document = document;
        view = document.Views.ActiveView ?? throw new InvalidOperationException("Select a modeling view.");
        if (view is RhinoPageView) throw new InvalidOperationException("Select a model viewport.");
        var vp = view.ActiveViewport;
        viewSerial = view.RuntimeSerialNumber;
        viewportId = vp.Id;
        saved = new ViewportInfo(vp);
        savedTarget = vp.CameraTarget;
        grid = vp.ConstructionGridVisible;
        axes = vp.ConstructionAxesVisible;
        worldAxes = vp.WorldAxesVisible;
        game = selectedGame ?? TrainingArena.Create();
        var scene = game.Definition.Scene;
        conduit = new WorldConduit(document.RuntimeSerialNumber, viewportId, scene.VisibleEdges, scene.DepthMesh, scene.Collision);
    }

    internal static PlaySession Start(RhinoDoc doc, GameSession? selectedGame = null)
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("The input adapter requires macOS.");
        if (Current != null) throw new InvalidOperationException("A Line CS session is already open.");
        var s = new PlaySession(doc, selectedGame);
        try
        {
            s.displayLease = ViewportDisplayLease.Enter(s.view);
            s.BeginCapture();
            s.audio = GameAudio.TryCreate();
            var vp = s.view.ActiveViewport;
            vp.ChangeToPerspectiveProjection(true, 35);
            vp.ConstructionGridVisible = vp.ConstructionAxesVisible = vp.WorldAxesVisible = false;
            s.conduit.Enabled = true;
            s.Present();
            RhinoApp.Closing += s.OnAppClosing;
            RhinoDoc.CloseDocument += s.OnClose;
            RhinoDoc.ActiveDocumentChanged += s.OnChangeDocument;
            s.timer.Elapsed += s.Pulse;
            s.previous = Stopwatch.GetTimestamp();
            Current = s;
            s.timer.Start();
            s.view.Redraw();
            return s;
        }
        catch { s.Dispose(); throw; }
    }

    private void OnAppClosing(object? sender, EventArgs args) => Dispose();

    private void OnClose(object? sender, DocumentEventArgs e)
    {
        if (e.DocumentSerialNumber == document.RuntimeSerialNumber) Dispose();
    }

    private void OnChangeDocument(object? sender, DocumentEventArgs e)
    {
        if (e.DocumentSerialNumber != document.RuntimeSerialNumber) Pause("document changed");
    }

    private void BeginCapture()
    {
        var result = MacInput.Begin(document);
        if (result == 1) { captureDeadline = 0; return; }
        if (result is -3 or -5)
        {
            // Command search can own the key window until the launch command returns.
            // Give the requested document a brief chance to become key. During this
            // interval no keys are consumed and the pointer is free.
            captureDeadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
            return;
        }
        throw new InvalidOperationException($"Could not capture the Rhino document window (input status {result}).");
    }

    private void Pause(string reason)
    {
        if (disposed || paused) return;
        paused = true;
        captureDeadline = 0;
        pauseMessage = $"Paused ({reason})  |  LineCsResume to play";
        MacInput.End();
        audio?.Stop();
        clock.Reset();
        Present();
        if (!document.IsClosing) view.Redraw();
        RhinoApp.WriteLine(pauseMessage + " or LineCsStop to exit.");
    }

    internal bool Resume(RhinoDoc doc)
    {
        if (!paused || disposed || doc.RuntimeSerialNumber != document.RuntimeSerialNumber ||
            doc.Views.ActiveView?.ActiveViewport.Id != viewportId) return false;
        try { BeginCapture(); }
        catch (InvalidOperationException e) { RhinoApp.WriteLine(e.Message); return false; }
        try
        {
            lastCamera = null;
            previous = Stopwatch.GetTimestamp();
            clock.Reset();
            paused = false;
            Present();
            view.Redraw();
            return true;
        }
        catch (Exception e)
        {
            Dispose();
            RhinoApp.WriteLine("Line CS could not resume: " + e.Message);
            return false;
        }
    }

    private void Pulse(object? sender, EventArgs args)
    {
        if (disposed || inPulse || paused) return;
        inPulse = true;
        try
        {
            if (document.Views.ActiveView?.ActiveViewport.Id != viewportId)
            {
                Pause("viewport changed");
                return;
            }
            if (captureDeadline != 0)
            {
                int attempt = MacInput.Begin(document);
                if (attempt == 1)
                {
                    captureDeadline = 0;
                    previous = Stopwatch.GetTimestamp();
                    Present();
                    view.Redraw();
                }
                else if (attempt is not (-3 or -5) || Stopwatch.GetTimestamp() >= captureDeadline)
                    Pause("activate the model window");
                return;
            }
            int status = MacInput.Status();
            if (status < 0) { Dispose(); return; }
            if (status == 0) { Pause(MacInput.FocusMessage()); return; }
            long now = Stopwatch.GetTimestamp();
            var step = clock.Advance(Stopwatch.GetElapsedTime(previous, now), Step);
            previous = now;
            SimulatedTicks += step.ExecutedTicks;
            DroppedTicks += step.DroppedTicks;
            SimulationCpuTicks += Stopwatch.GetTimestamp() - now;
            if (step.ExecutedTicks == 0) return;
            Present();
            view.Redraw();
        }
        catch (Exception e)
        {
            Dispose();
            RhinoApp.WriteLine("Line CS session stopped: " + e.Message);
        }
        finally { inPulse = false; }
    }

    private void Step()
    {
        var snapshot = game.Step(MacInput.Consume());
        if (feedbackRound != snapshot.Round)
        {
            if (feedbackRound != 0) audio?.Stop();
            hitUntil = hurtUntil = 0;
            lastHit = HitRegion.None;
            feedbackRound = snapshot.Round;
        }
        foreach (var shot in snapshot.RecentShots)
        {
            if (shot.Tick != snapshot.Tick || shot.Damage <= 0) continue;
            if (shot.ShooterId == snapshot.LocalActorId)
            {
                lastHit = shot.Region;
                hitUntil = snapshot.Tick + 18;
            }
            if (shot.HitActorId == snapshot.LocalActorId) hurtUntil = snapshot.Tick + 18;
        }
        if (!snapshot.Sounds.IsDefaultOrEmpty)
        {
            var listener = SessionView.Select(snapshot, nextRoundTick, FixedTickClock.TicksPerSecond).Actor;
            foreach (var cue in snapshot.Sounds)
            {
                bool accepted = audio?.Emit(cue.Kind, cue.Position, listener.Center) == true;
                if (cue.Kind == GameSoundKind.Footstep)
                {
                    footstepSounds++;
                    if (accepted) acceptedFootsteps++;
                }
                else if (cue.Kind == GameSoundKind.Shot)
                {
                    shotSounds++;
                    if (accepted) acceptedShotSounds++;
                }
            }
        }
        if (snapshot.Outcome.Length > 0) LastRoundOutcome = snapshot.Outcome;
        foreach (var ev in game.LastEvents)
        {
            if (ev.Kind == "round-end") nextRoundTick = snapshot.Tick + game.Definition.Rules.IntermissionTicks;
            if (ev.Kind == "pickup") Pickups++;
            if (ev.Kind == "shot") Shots++;
            if (ev.Kind == "eliminated") Eliminations++;
            if (ev.Kind == "c4-planted") Plants++;
            if (ev.Kind == "c4-defused") Defuses++;
            if (ev.Kind == "c4-exploded") Explosions++;
        }
    }

    private void Present()
    {
        var frame = game.Snapshot;
        var presentation = SessionView.Select(frame, nextRoundTick, FixedTickClock.TicksPerSecond);
        var actor = presentation.Actor;
        CameraActorId = actor.Id;
        StatusText = paused ? pauseMessage : captureDeadline != 0 ? "Waiting for the model window" : presentation.Status;
        conduit.Publish(frame, CameraActorId, StatusText,
            frame.Tick < hitUntil ? lastHit : HitRegion.None, frame.Tick < hurtUntil);
        if (paused) return;

        var eye = WorldConduit.ToPoint(actor.Center) + Vector3d.ZAxis * (actor.Posture == Stance.Crouch ? 10 : 22);
        var camera = (eye, actor.Yaw, presentation.Pitch);
        if (lastCamera == camera) return;
        lastCamera = camera;
        var look = new Vector3d(Math.Cos(presentation.Pitch) * Math.Cos(actor.Yaw),
            Math.Cos(presentation.Pitch) * Math.Sin(actor.Yaw), Math.Sin(presentation.Pitch));
        var vp = view.ActiveViewport;
        vp.SetCameraLocations(eye + look * 128, eye);
        vp.CameraUp = Vector3d.ZAxis;
        vp.SetClippingPlanes(conduit.MapBounds);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (ReferenceEquals(this, Current)) Current = null;
        timer.Stop();
        timer.Elapsed -= Pulse;
        RhinoApp.Closing -= OnAppClosing;
        RhinoDoc.CloseDocument -= OnClose;
        RhinoDoc.ActiveDocumentChanged -= OnChangeDocument;
        try { MacInput.End(); }
        finally
        {
            try { audio?.Dispose(); }
            finally
            {
                try { conduit.Dispose(); }
                finally { RestoreView(); }
            }
        }
    }

    private void RestoreView()
    {
        try { displayLease?.Dispose(); }
        finally
        {
            try
            {
                if (!document.IsClosing && RhinoView.FromRuntimeSerialNumber(viewSerial) is { } live &&
                    live.ActiveViewport.Id == viewportId)
                {
                    var vp = live.ActiveViewport;
                    vp.SetViewProjection(saved, false);
                    vp.SetCameraTarget(savedTarget, false);
                    vp.ConstructionGridVisible = grid;
                    vp.ConstructionAxesVisible = axes;
                    vp.WorldAxesVisible = worldAxes;
                    live.Redraw();
                }
            }
            finally { saved.Dispose(); timer.Dispose(); }
        }
    }
}

[Guid("6969B7E6-5465-466C-934A-31C46CCD4A83")]
public sealed class PlayCommand : Command
{
    public override string EnglishName => "LineCsPlay";
    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        try { PlaySession.Start(doc); RhinoApp.WriteLine("Grid Yard: WASD, mouse, click, Space jump, C crouch, E use, Esc exit."); return Result.Success; }
        catch (Exception e) { RhinoApp.WriteLine(e.Message); return Result.Failure; }
    }
}

[Guid("255A0AB9-649A-47C7-A54D-AE9F8AF105DB")]
public sealed class ResumeCommand : Command
{
    public override string EnglishName => "LineCsResume";
    protected override Result RunCommand(RhinoDoc doc, RunMode mode) =>
        PlaySession.Current?.Resume(doc) == true ? Result.Success : Result.Nothing;
}

[Guid("77842CCF-49F3-4F58-8B72-7CD47075626D")]
public sealed class StopCommand : Command
{
    public override string EnglishName => "LineCsStop";
    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        PlaySession.Current?.Dispose();
        return Result.Success;
    }
}
