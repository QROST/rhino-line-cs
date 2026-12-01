using System.Numerics;
using LineCs.Contracts;

namespace LineCs.RhinoHost;

// Calls are serialized with the owning PlaySession on Rhino's UI thread.
internal sealed class GameAudio : IDisposable
{
    private nint handle;
    private GameAudio(nint handle) => this.handle = handle;

    internal static GameAudio? TryCreate()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        var handle = MacNative.CreateAudio();
        return handle == 0 ? null : new GameAudio(handle);
    }

    internal bool Emit(GameSoundKind kind, Vector3 source, Vector3 listener)
    {
        int clip = kind switch { GameSoundKind.Footstep => 0, GameSoundKind.Shot => 1, _ => -1 };
        return handle != 0 && MacNative.EmitAudio(handle, clip, Vector3.Distance(source, listener)) != 0;
    }

    internal void Stop()
    {
        if (handle != 0) MacNative.StopAudio(handle);
    }

    public void Dispose()
    {
        if (handle == 0) return;
        MacNative.DestroyAudio(handle);
        handle = 0;
    }
}
