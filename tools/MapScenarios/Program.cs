using System.Globalization;
using System.Text.Json;
using LineCs.MapPlay;
using LineCs.MapScenarios;

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: MapScenarioRunner <selected-de_dust2.bsp> [ordinary-seed ...]");
    return 2;
}
var match = SelectedMaps.Load(args[0], SelectedMaps.Dust2).Definition;
var cases = Dust2Scenarios.Run(match);
var ordinary = args.Skip(1).Select(a => Dust2Scenarios.ObserveOrdinary(match,ulong.Parse(a,CultureInfo.InvariantCulture))).ToArray();
Console.WriteLine(JsonSerializer.Serialize(new { ScenarioSuite=cases, OrdinaryMatches=ordinary },
    new JsonSerializerOptions { WriteIndented=true, IncludeFields=true }));
return cases.Passed ? 0 : 1;
