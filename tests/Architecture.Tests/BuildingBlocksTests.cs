using System.Reflection;
using BuildingBlocks.Web;
using NetArchTest.Rules;

namespace Architecture.Tests;

/// <summary>
/// The shared assemblies know nothing about modules, and only BuildingBlocks.Web knows about ASP.NET
/// Core. Every module's Infrastructure contains exactly one <see cref="IModule"/>.
/// </summary>
public class BuildingBlocksTests
{
    private static readonly Assembly SharedKernelAssembly = typeof(SharedKernel.Result).Assembly;
    private static readonly Assembly BuildingBlocksAssembly = typeof(BuildingBlocks.ICurrentUser).Assembly;
    private static readonly Assembly WebAssembly = typeof(IModule).Assembly;

    private static string[] ModulePrefixes =>
        [.. ModuleAssemblies.All.Select(a => a.GetName().Name!)];

    [Fact]
    public void SharedKernel_DependsOnNothingInTheSolution()
    {
        TestResult result = Types.InAssembly(SharedKernelAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(["BuildingBlocks", "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", .. ModulePrefixes])
            .GetResult();

        ArchAssert.Passes(SharedKernelAssembly, result);
    }

    [Fact]
    public void BuildingBlocks_DoesNotDependOnAspNetCoreOrModules()
    {
        TestResult result = Types.InAssembly(BuildingBlocksAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(["BuildingBlocks.Web", "Microsoft.AspNetCore", .. ModulePrefixes])
            .GetResult();

        ArchAssert.Passes(BuildingBlocksAssembly, result);
    }

    [Fact]
    public void BuildingBlocksWeb_DoesNotDependOnModules()
    {
        TestResult result = Types.InAssembly(WebAssembly).ShouldNot().HaveDependencyOnAny(ModulePrefixes).GetResult();

        ArchAssert.Passes(WebAssembly, result);
    }

    [Fact]
    public void EveryModuleInfrastructure_HasExactlyOneModule()
    {
        foreach (Assembly assembly in ModuleAssemblies.WithSuffix(".Infrastructure"))
        {
            Assert.Single(ModuleDiscovery.DiscoverModules(assembly));
        }
    }
}
