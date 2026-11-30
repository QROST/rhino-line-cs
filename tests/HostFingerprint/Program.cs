using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

using var file = File.OpenRead(args.Single());
using var assembly = new PEReader(file);
var metadata = assembly.GetMetadataReader();
Console.WriteLine(metadata.GetGuid(metadata.GetModuleDefinition().Mvid));
