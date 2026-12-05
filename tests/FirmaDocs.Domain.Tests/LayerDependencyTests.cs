using System.Reflection;

namespace FirmaDocs.Domain.Tests;

// ADR 0009: the domain depends on nothing but the .NET base library.
public class LayerDependencyTests
{
    [Fact]
    public void Domain_references_only_the_dotnet_base_library()
    {
        var domain = Assembly.Load("FirmaDocs.Domain");

        var otherReferences = domain.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => !IsBaseLibrary(name));

        Assert.Empty(otherReferences);
    }

    private static bool IsBaseLibrary(string assemblyName) =>
        assemblyName is "System" or "netstandard" or "mscorlib"
        || assemblyName.StartsWith("System.", StringComparison.Ordinal);
}
