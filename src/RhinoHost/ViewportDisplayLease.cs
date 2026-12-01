using Rhino.Display;

namespace LineCs.RhinoHost;

internal sealed class ViewportDisplayLease : IDisposable
{
    private readonly uint viewSerial;
    private readonly Guid viewportId;
    private readonly DisplayModeDescription original;
    private bool disposed;

    private ViewportDisplayLease(RhinoView view)
    {
        viewSerial = view.RuntimeSerialNumber;
        viewportId = view.ActiveViewport.Id;
        original = view.ActiveViewport.DisplayMode
            ?? throw new InvalidOperationException("The modeling viewport has no active display mode.");
    }

    // The session owns the redraw after both the mode and camera have been applied.
    internal static ViewportDisplayLease Enter(RhinoView view)
    {
        var lease = new ViewportDisplayLease(view);
        try
        {
            if (lease.original.Id != DisplayModeDescription.WireframeId)
            {
                using var wireframe = DisplayModeDescription.GetDisplayMode(DisplayModeDescription.WireframeId)
                    ?? throw new InvalidOperationException("Rhino's Wireframe display mode is unavailable.");
                view.ActiveViewport.DisplayMode = wireframe;
                using var applied = view.ActiveViewport.DisplayMode;
                if (applied?.Id != wireframe.Id)
                    throw new InvalidOperationException("Rhino could not switch the game viewport to Wireframe.");
            }
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try
        {
            var view = RhinoView.FromRuntimeSerialNumber(viewSerial);
            if (view?.Document is not { IsClosing: false } || view.MainViewport.Id != viewportId) return;
            var vp = view.MainViewport;
            using var current = vp.DisplayMode;
            if (current?.Id != original.Id) vp.DisplayMode = original;
        }
        finally { original.Dispose(); }
    }
}
