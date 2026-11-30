using System.Runtime.InteropServices;
using LineCs.MapPlay;
using Rhino;
using Rhino.Commands;

namespace LineCs.RhinoHost;

internal static class MapLaunch
{
    internal static Result Open(RhinoDoc doc, string key)
    {
        var path = Environment.GetEnvironmentVariable(key == SelectedMaps.Iceworld
            ? "LINECS_ICEWORLD_BSP" : "LINECS_DUST2_BSP");
        if (string.IsNullOrWhiteSpace(path))
        {
            var chooser = new Rhino.UI.OpenFileDialog
                { Title = $"Select {key}.bsp", Filter = "GoldSrc maps (*.bsp)|*.bsp" };
            if (!chooser.ShowOpenDialog()) return Result.Cancel;
            path = chooser.FileName;
        }
        try
        {
            // Validate and prepare the selected file before replacing a working session.
            var game = SelectedMaps.Load(path, key, 22);
            PlaySession.Current?.Dispose();
            PlaySession.Start(doc, game);
            RhinoApp.WriteLine($"Line CS: {game.Definition.Scene.Identity.Name} | {game.Definition.Scene.Identity.Sha256}");
            return Result.Success;
        }
        catch (Exception e) { RhinoApp.WriteLine("Line CS: " + e.Message); return Result.Failure; }
    }
}

[Guid("0A24FD8C-0F62-4D71-B12A-62963ACCAEF1")]
public sealed class IceworldCommand : Command
{
    public override string EnglishName => "LineCsIceworld";
    protected override Result RunCommand(RhinoDoc doc, RunMode mode) => MapLaunch.Open(doc, SelectedMaps.Iceworld);
}

[Guid("3BCF74A8-F2B4-4E23-A4C7-88F60664D15B")]
public sealed class Dust2Command : Command
{
    public override string EnglishName => "LineCsDust2";
    protected override Result RunCommand(RhinoDoc doc, RunMode mode) => MapLaunch.Open(doc, SelectedMaps.Dust2);
}
