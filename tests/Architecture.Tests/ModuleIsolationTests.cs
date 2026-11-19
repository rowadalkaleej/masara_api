using System.Reflection;
using System.Runtime.CompilerServices;
using NetArchTest.Rules;

namespace Architecture.Tests;

/// <summary>
/// Modules talk to each other only through <c>*.Contracts</c>. No module may depend on another module's
/// Domain, Application or Infrastructure, nor grant InternalsVisibleTo across a module boundary.
/// </summary>
public class ModuleIsolationTests
{
    [Fact]
    public void AllModuleAssemblies_AreDiscovered() =>
        Assert.Equal(ModuleAssemblies.ModuleNames.Count * ModuleAssemblies.Layers.Length, ModuleAssemblies.All.Count);

    [Fact]
    public void Modules_MustNotReferenceEachOthersInternalLayers()
    {
        foreach (Assembly assembly in ModuleAssemblies.All)
        {
            string ownModule = ModuleAssemblies.ModuleOf(assembly.GetName().Name!);
            string[] forbidden =
                [.. ModuleAssemblies.All
                    .Select(a => a.GetName().Name!)
                    .Where(n => ModuleAssemblies.ModuleOf(n) != ownModule && !n.EndsWith(".Contracts", StringComparison.Ordinal))];

            TestResult result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(forbidden).GetResult();

            ArchAssert.Passes(assembly, result);
        }
    }

    [Fact]
    public void Modules_MustNotGrantInternalsVisibleToAcrossAModuleBoundary()
    {
        foreach (Assembly assembly in ModuleAssemblies.All)
        {
            string ownModule = ModuleAssemblies.ModuleOf(assembly.GetName().Name!);
            List<string> crossModuleGrants =
                [.. assembly.GetCustomAttributes<InternalsVisibleToAttribute>()
                    .Select(a => new AssemblyName(a.AssemblyName).Name!)
                    .Where(grantee => ModuleAssemblies.ModuleOf(grantee) != ownModule)];

            Assert.True(
                crossModuleGrants.Count == 0,
                $"{assembly.GetName().Name} grants InternalsVisibleTo across a module boundary: {string.Join(", ", crossModuleGrants)}");
        }
    }

    [Fact]
    public void OnlyContractsTypes_ArePublic()
    {
        foreach (string layer in new[] { ".Domain", ".Application", ".Infrastructure" })
        {
            foreach (Assembly assembly in ModuleAssemblies.WithSuffix(layer))
            {
                TestResult result = Types.InAssembly(assembly).Should().NotBePublic().GetResult();

                ArchAssert.Passes(assembly, result);
            }
        }
    }
}
