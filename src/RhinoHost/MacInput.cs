using LineCs.Contracts;
using Rhino;

namespace LineCs.RhinoHost;

internal static class MacInput
{
    internal static int Begin(RhinoDoc document) =>
        MacNative.BeginInput(Rhino.UI.RhinoEtoApp.MainWindowForDocument(document)?.NativeHandle ?? 0);
    internal static string FocusMessage() => MacNative.PauseReason() switch
    {
        1 => "Rhino lost focus",
        2 => "dialog opened",
        3 => "document lost focus",
        4 => "menu opened",
        5 => "keyboard shortcut",
        6 => "another window received input",
        _ => "input released"
    };
    internal static void End() => MacNative.EndInput();
    internal static int Status() => MacNative.InputStatus();

    internal static InputCommand Consume()
    {
        MacNative.ReadInput(out var buttons, out var dx, out var dy);
        return new((Buttons)buttons, (float)(-dx * .003), (float)(-dy * .003));
    }
}
