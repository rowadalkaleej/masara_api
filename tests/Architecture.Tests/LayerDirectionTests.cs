using System.Reflection;
using NetArchTest.Rules;

namespace Architecture.Tests;

/// <summary>
/// Inside a module: Domain depends only on SharedKernel; Contracts never depends on its own module's
/// Domain, Application or Infrastructure; Infrastructure never depends on its own Application.
/// </summary>
public class LayerDirectionTests
{
    [Fact]
    public void Domain_DependsOnNothingButSharedKernel()
    {
        foreach (Assembly assembly in ModuleAssemblies.WithSuffix(".Domain"))
        {
            TestResult result = Types.InAssembly(assembly)
                .ShouldNot()
                .HaveDependencyOnAny("BuildingBlocks", "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore")
                .GetResult();

            ArchAssert.Passes(assembly, result);
        }
    }

    [Fact]
    public void Contracts_DoNotDependOnTheirOwnModuleInternals()
    {
        foreach (Assembly assembly in ModuleAssemblies.WithSuffix(".Contracts"))
        {
            string module = ModuleAssemblies.ModuleOf(assembly.GetName().Name!);
            TestResult result = Types.InAssembly(assembly)
                .ShouldNot()
                .HaveDependencyOnAny($"{module}.Domain", $"{module}.Application", $"{module}.Infrastructure")
                .GetResult();

            ArchAssert.Passes(assembly, result);
        }
    }

    [Fact]
    public void Infrastructure_DoesNotReferenceItsOwnApplication()
    {
        foreach (Assembly assembly in ModuleAssemblies.WithSuffix(".Infrastructure"))
        {
            string module = ModuleAssemblies.ModuleOf(assembly.GetName().Name!);

            Assert.DoesNotContain(
                assembly.GetReferencedAssemblies(),
                r => r.Name == $"{module}.Application");
        }
    }

    [Fact]
    public void Application_DoesNotDependOnAspNetCore()
    {
        foreach (Assembly assembly in ModuleAssemblies.WithSuffix(".Application"))
        {
            TestResult result = Types.InAssembly(assembly)
                .ShouldNot()
                .HaveDependencyOn("Microsoft.AspNetCore")
                .GetResult();

            ArchAssert.Passes(assembly, result);
        }
    }
}
