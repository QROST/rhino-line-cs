using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

foreach (string path in args)
{
    using var file = File.OpenRead(path);
    using var assembly = new PEReader(file);
    var metadata = assembly.GetMetadataReader();
    Console.WriteLine(metadata.GetGuid(metadata.GetModuleDefinition().Mvid));
}
