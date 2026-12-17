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

    /// <summary>
    /// Foundation modules never depend on the educational modules, even their Contracts (Identity's default role
    /// permissions name Education and Diagnosis codes as literals). Diagnosis and Education stay independent of each
    /// other (Diagnosis v2 step 1, architecture.md §1): Education refers to diagnosis categories and diagnoses by
    /// definition type key only, and Diagnosis learns their usage through the shared usage providers.
    /// </summary>
    [Theory]
    [InlineData("Identity", new[] { "Education", "Students", "Diagnosis", "Notifications" })]
    [InlineData("Organization", new[] { "Education", "Students", "Diagnosis", "Notifications" })]
    [InlineData("Configuration", new[] { "Education", "Students", "Diagnosis", "Notifications" })]
    [InlineData("Diagnosis", new[] { "Education", "Students", "Notifications" })]
    [InlineData("Education", new[] { "Students", "Diagnosis", "Notifications" })]
    [InlineData("Students", new[] { "Diagnosis", "Notifications" })]
    public void Modules_DoNotDependOnLaterModules(string module, string[] laterModules)
    {
        string[] forbidden = [.. laterModules.SelectMany(m => ModuleAssemblies.Layers.Select(l => m + l))];
        foreach (Assembly assembly in ModuleAssemblies.All.Where(a => ModuleAssemblies.ModuleOf(a.GetName().Name!) == module))
        {
            ArchAssert.Passes(assembly, Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(forbidden).GetResult());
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
