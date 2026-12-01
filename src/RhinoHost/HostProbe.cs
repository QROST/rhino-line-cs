using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Rhino;
using Rhino.Commands;
using Rhino.PlugIns;

[assembly: Guid("9FA64428-12EE-4C83-B3C6-C07794E95F65")]

namespace LineCs.RhinoHost;

[Guid("9FA64428-12EE-4C83-B3C6-C07794E95F65")]
public sealed class LineCsPlugin : PlugIn { }

[CommandStyle(Style.ScriptRunner)]
[Guid("F9BE46C2-35E6-479F-9CF5-7D2B232E54FB")]
public sealed class HostProbe : Command
{
    public override string EnglishName => "LineCsHostProbe";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        var assembly = typeof(HostProbe).Assembly;
        var buildId = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "LineCsBuildId").Value;
        RhinoApp.WriteLine($"Line CS build {buildId}, MVID {assembly.ManifestModule.ModuleVersionId}");
        var request = Environment.GetEnvironmentVariable("LINE_CS_PROBE_DIR");
        if (request is null) return Result.Success;
        var nonce = Path.GetFileName(request);
        if (!Guid.TryParseExact(nonce, "N", out _) || RhinoApp.InvokeRequired ||
            !String.Equals(Path.GetFullPath(doc.Path), Path.Combine(request, "probe.3dm"), StringComparison.Ordinal))
            return Result.Failure;

        var scene = Environment.GetEnvironmentVariable("LINE_CS_PROBE_SCENE");
        if (scene == "command-return" && CommandReturnProbe.Receipt is null)
        {
            CommandReturnProbe.Arm(doc,request);
            return Result.Success;
        }
        using var file = File.OpenRead(assembly.Location);
        var render = Environment.GetEnvironmentVariable("LINE_CS_PROBE_SCENE") == "render"
            ? RenderProbe.Measure(doc, request) : null;
        var play = scene == "play" ? PlayProbe.Measure(doc, request) : null;
        var maps = scene is "maps" or "iceworld" or "soak" ? MapProbe.Measure(doc, request, scene) : null;
        var runtime = new Dictionary<string, object>();
        var folder = Path.GetDirectoryName(assembly.Location)!;
        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (loaded.IsDynamic || string.IsNullOrEmpty(loaded.Location)) continue;
            string name = Path.GetFileName(loaded.Location);
            if (name != Path.GetFileName(assembly.Location) && !File.Exists(Path.Combine(folder, name))) continue;
            if (runtime.ContainsKey(name)) return Result.Failure;
            using var binary = File.OpenRead(loaded.Location);
            runtime[name] = new { mvid = loaded.ManifestModule.ModuleVersionId,
                sha256 = Convert.ToHexString(SHA256.HashData(binary)).ToLowerInvariant() };
        }
        var evidence = new
        {
            nonce, buildId, render, play, maps, commandReturn=CommandReturnProbe.Receipt, runtime, mvid = assembly.ManifestModule.ModuleVersionId,
            artifactSha256 = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant(),
            resolvedAssembly = assembly.Location, pid = Environment.ProcessId, rhino = RhinoApp.Version.ToString(),
            dotnet = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            documentSerial = doc.RuntimeSerialNumber, documentObjectCount = doc.Objects.Count,
            documentModified = doc.Modified, uiThread = !RhinoApp.InvokeRequired,
            viewport = doc.Views.ActiveView?.ActiveViewport.Id,
            utc = DateTimeOffset.UtcNow
        };
        var temp = Path.Combine(request, "loaded.tmp");
        File.WriteAllText(temp, JsonSerializer.Serialize(evidence, new JsonSerializerOptions { IncludeFields = true }));
        File.Move(temp, Path.Combine(request, "loaded.json"));
        return Result.Success;
    }
}
