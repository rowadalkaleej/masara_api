using System.Reflection;
using BuildingBlocks.Web;

namespace Architecture.Tests;

/// <summary>
/// Discovers module assemblies by naming convention (<c>&lt;Module&gt;.Contracts/.Domain/.Application/.Infrastructure</c>)
/// from this test project's output directory. The module list comes from
/// <see cref="ModuleDependencyOrder.SchemaOrder"/> so a module added there but not referenced here fails
/// the liveness check instead of silently escaping every rule.
/// </summary>
internal static class ModuleAssemblies
{
    public static readonly string[] Layers = [".Contracts", ".Domain", ".Application", ".Infrastructure"];

    private static readonly Lazy<IReadOnlyList<Assembly>> Loaded = new(LoadAll);

    /// <summary>Module names derived from the schema order ("identity" → "Identity"), minus "shared".</summary>
    public static IReadOnlyList<string> ModuleNames { get; } =
        [.. ModuleDependencyOrder.SchemaOrder
            .Where(s => s != "shared")
            .Select(s => char.ToUpperInvariant(s[0]) + s[1..])];

    public static IReadOnlyList<Assembly> All => Loaded.Value;

    public static IReadOnlyList<Assembly> WithSuffix(string suffix) =>
        [.. All.Where(a => a.GetName().Name!.EndsWith(suffix, StringComparison.Ordinal))];

    /// <summary>The module prefix of an assembly name: "Identity" from "Identity.Domain".</summary>
    public static string ModuleOf(string assemblyName)
    {
        int dot = assemblyName.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? assemblyName : assemblyName[..dot];
    }

    private static IReadOnlyList<Assembly> LoadAll()
    {
        string baseDir = AppContext.BaseDirectory;
        List<Assembly> assemblies = [];
        foreach (string module in ModuleNames)
        {
            foreach (string layer in Layers)
            {
                string path = Path.Combine(baseDir, module + layer + ".dll");
                if (!File.Exists(path))
                {
                    throw new InvalidOperationException(
                        $"{module}{layer}.dll is not in the test output. Reference its project from Architecture.Tests.csproj.");
                }

                assemblies.Add(Assembly.LoadFrom(path));
            }
        }

        return assemblies;
    }
}
