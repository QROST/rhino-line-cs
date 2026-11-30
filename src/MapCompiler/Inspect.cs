using System.Text.Json;
using LineCs.MapCompiler;

if (args.Length is < 3 or > 4)
{
    Console.Error.WriteLine("Usage: MapCompiler path.bsp source version [pinned-sha256]");
    return 2;
}
try
{
    var map = GoldSrcMap.Load(args[0], args[1], args[2], args.ElementAtOrDefault(3));
    var scene = map.Geometry;
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        schema = 1,
        scene.Identity,
        collisionSha256 = ((LineCs.Contracts.ICollisionIdentity)scene.Collision).CollisionSha256,
        dialect = "GoldSrc BSP v30",
        coordinateSystem = "native X/Y/Z-up, unit scale 1",
        visibleEdges = scene.VisibleEdges.Length,
        depthTriangles = scene.DepthMesh.Length,
        candidateWaypoints = scene.Navigation.Nodes.Length,
        candidateDirectedLinks = scene.Navigation.Links.Length,
        controllerVerifiedLinks = scene.Navigation.Links.Count(l => l.TraversalVerified),
        entities = map.Entities.GroupBy(e => e.ClassName).ToDictionary(g => g.Key, g => g.Count()),
        visualOnlyBrushes = map.VisualOnlyBrushes.Length,
        roundEndBreakables = map.RoundEndBreakables.Length,
        triggers = map.TriggerVolumes.Select(e => new { e.ClassName, e.Model }),
        deferredBrushes = map.DeferredBrushModels.Select(e => new { e.ClassName, e.Model })
    }, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}
catch (Exception e) when (e is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
