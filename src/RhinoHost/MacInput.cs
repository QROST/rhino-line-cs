using System.Runtime.InteropServices;
using LineCs.Contracts;
using Rhino;

namespace LineCs.RhinoHost;

internal static class MacInput
{
    static MacInput()
    {
        NativeLibrary.SetDllImportResolver(typeof(MacInput).Assembly, (name, assembly, _) =>
            name == "linecsinput" ? NativeLibrary.Load(Path.Combine(
                Path.GetDirectoryName(assembly.Location)!, "liblinecsinput.dylib")) : 0);
    }

    [DllImport("linecsinput", EntryPoint = "linecs_input_begin")] private static extern int Begin(nint documentHandle);
    internal static int Begin(RhinoDoc document) =>
        Begin(Rhino.UI.RhinoEtoApp.MainWindowForDocument(document)?.NativeHandle ?? 0);
    [DllImport("linecsinput", EntryPoint = "linecs_input_pause_reason")] private static extern int PauseReason();
    internal static string FocusMessage() => PauseReason() switch
    {
        1 => "Rhino lost focus",
        2 => "dialog opened",
        3 => "document lost focus",
        4 => "menu opened",
        5 => "keyboard shortcut",
        6 => "another window received input",
        _ => "input released"
    };
    [DllImport("linecsinput", EntryPoint = "linecs_input_end")] internal static extern void End();
    [DllImport("linecsinput", EntryPoint = "linecs_input_status")] internal static extern int Status();
    [DllImport("linecsinput", EntryPoint = "linecs_input_read")]
    private static extern void Read(out int buttons, out double dx, out double dy);

    internal static InputCommand Consume()
    {
        Read(out var buttons, out var dx, out var dy);
        return new((Buttons)buttons, (float)(-dx * .003), (float)(-dy * .003));
    }
}
