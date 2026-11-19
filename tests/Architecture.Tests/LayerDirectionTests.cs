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
                .HaveDependencyOnAny(["BuildingBlocks", "Microsoft.EntityFrameworkCore", .. WebNamespaces])
                .GetResult();

            ArchAssert.Passes(assembly, result);
            AssertNoAspNetCoreAssemblyReference(assembly);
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
                .HaveDependencyOnAny(WebNamespaces)
                .GetResult();

            ArchAssert.Passes(assembly, result);
            AssertNoAspNetCoreAssemblyReference(assembly);
        }
    }

    /// <summary>
    /// The ASP.NET Core web stack, by namespace. <c>Microsoft.AspNetCore.Identity</c> is deliberately not
    /// listed: its user entity, hasher and stores ship in <c>Microsoft.Extensions.Identity.*</c> assemblies with
    /// no web dependency, and Identity's Domain and Application use them. The assembly check below keeps the
    /// web stack itself out (<c>Microsoft.AspNetCore.Identity.EntityFrameworkCore</c>, the stores' EF Core
    /// mapping, is the one <c>Microsoft.AspNetCore.*</c> assembly allowed, since handlers query its sets).
    /// </summary>
    private static readonly string[] WebNamespaces =
    [
        "Microsoft.AspNetCore.Http",
        "Microsoft.AspNetCore.Mvc",
        "Microsoft.AspNetCore.Routing",
        "Microsoft.AspNetCore.Builder",
        "Microsoft.AspNetCore.Hosting",
        "Microsoft.AspNetCore.Authentication",
        "Microsoft.AspNetCore.Authorization",
        "Microsoft.AspNetCore.Cors",
        "Microsoft.AspNetCore.RateLimiting",
        "Microsoft.AspNetCore.WebUtilities",
        "BuildingBlocks.Web",
    ];

    private static void AssertNoAspNetCoreAssemblyReference(Assembly assembly) =>
        Assert.DoesNotContain(
            assembly.GetReferencedAssemblies(),
            r => r.Name!.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                && !r.Name.StartsWith("Microsoft.AspNetCore.Identity", StringComparison.Ordinal));
}
