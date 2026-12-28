using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Planner.Engine.Tests;

public class EngineIsolationTests
{
    private static readonly string[] ForbiddenNamespacePrefixes = { "System.Net" };

    private static readonly string[] ForbiddenIoTypes =
    {
        "System.IO.File", "System.IO.FileInfo", "System.IO.FileStream",
        "System.IO.Directory", "System.IO.DirectoryInfo",
    };

    [Fact]
    [Trait("Requirement", "ENG-002")]
    public void Engine_assembly_makes_no_file_or_network_calls()
    {
        var path = Assembly.Load("Planner.Engine").Location;
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();

        var violations = new List<string>();
        foreach (var handle in metadata.TypeReferences)
        {
            var reference = metadata.GetTypeReference(handle);
            var ns = metadata.GetString(reference.Namespace);
            var name = ns + "." + metadata.GetString(reference.Name);

            if (ForbiddenNamespacePrefixes.Any(p => ns.StartsWith(p, StringComparison.Ordinal))
                || ForbiddenIoTypes.Contains(name))
                violations.Add(name);
        }

        Assert.Empty(violations);
    }
}
