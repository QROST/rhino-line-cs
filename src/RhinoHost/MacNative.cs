using System.Runtime.InteropServices;

namespace LineCs.RhinoHost;

// Input and audio share the dylib beside the loaded .rhp. Its resolver must
// exist before either adapter reaches its first P/Invoke, in either order.
internal static class MacNative
{
    private const string Library = "linecsinput";
    static MacNative() =>
        NativeLibrary.SetDllImportResolver(typeof(MacNative).Assembly, (name, assembly, _) =>
            name == Library ? NativeLibrary.Load(Path.Combine(
                Path.GetDirectoryName(assembly.Location)!, "liblinecsinput.dylib")) : 0);

    [DllImport(Library, EntryPoint = "linecs_input_begin")] internal static extern int BeginInput(nint window);
    [DllImport(Library, EntryPoint = "linecs_input_pause_reason")] internal static extern int PauseReason();
    [DllImport(Library, EntryPoint = "linecs_input_status")] internal static extern int InputStatus();
    [DllImport(Library, EntryPoint = "linecs_input_end")] internal static extern void EndInput();
    [DllImport(Library, EntryPoint = "linecs_input_read")] internal static extern void ReadInput(out int buttons, out double dx, out double dy);

    [DllImport(Library, EntryPoint = "linecs_audio_create")] internal static extern nint CreateAudio();
    [DllImport(Library, EntryPoint = "linecs_audio_emit")] internal static extern int EmitAudio(nint audio, int kind, float distance);
    [DllImport(Library, EntryPoint = "linecs_audio_stop")] internal static extern void StopAudio(nint audio);
    [DllImport(Library, EntryPoint = "linecs_audio_destroy")] internal static extern void DestroyAudio(nint audio);
}
