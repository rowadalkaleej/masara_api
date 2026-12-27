using System.Reflection;
using System.Runtime.CompilerServices;
using BuildingBlocks.Messaging;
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
    /// permissions name Catalog and Education codes as literals), and Catalog and Education stay independent of each
    /// other: they refer to each other's definition types by key only.
    /// </summary>
    [Theory]
    [InlineData("Identity", new[] { "Catalog", "Education", "Students", "Diagnosis", "Notifications", "Iep", "Conversations" })]
    [InlineData("Organization", new[] { "Catalog", "Education", "Students", "Diagnosis", "Notifications", "Iep", "Conversations" })]
    [InlineData("Configuration", new[] { "Catalog", "Education", "Students", "Diagnosis", "Notifications", "Iep", "Conversations" })]
    [InlineData("Catalog", new[] { "Education", "Students", "Diagnosis", "Notifications", "Iep", "Conversations" })]
    [InlineData("Education", new[] { "Catalog", "Students", "Diagnosis", "Notifications", "Iep", "Conversations" })]
    [InlineData("Students", new[] { "Diagnosis", "Notifications", "Iep", "Conversations" })]
    [InlineData("Diagnosis", new[] { "Notifications", "Iep", "Conversations" })]
    [InlineData("Notifications", new[] { "Iep", "Conversations" })]
    [InlineData("Iep", new[] { "Conversations" })]
    public void Modules_DoNotDependOnLaterModules(string module, string[] laterModules)
    {
        string[] forbidden = [.. laterModules.SelectMany(m => ModuleAssemblies.Layers.Select(l => m + l))];
        foreach (Assembly assembly in ModuleAssemblies.All.Where(a => ModuleAssemblies.ModuleOf(a.GetName().Name!) == module))
        {
            ArchAssert.Passes(assembly, Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(forbidden).GetResult());
        }
    }

    /// <summary>What a module's commands and queries do is for its own endpoints: another module reads through the interfaces of
    /// its <c>*.Contracts</c> and changes something there with an integration event (rule 10).</summary>
    [Fact]
    public void Modules_DoNotUseEachOthersCommandsAndQueries()
    {
        // Breaches from before this test. Do not add one: a type that no longer breaks the rule is taken off the list.
        string[] known = ["Education.Application.Features.Teaching.CreateTeacherHandler"];
        ILookup<string, string> messages = ModuleAssemblies.WithSuffix(".Contracts")
            .SelectMany(a => a.GetTypes().Where(IsMessage), (a, t) => (Module: ModuleAssemblies.ModuleOf(a.GetName().Name!), Name: t.FullName!))
            .ToLookup(m => m.Module, m => m.Name);

        IEnumerable<string> breaches = ModuleAssemblies.All.SelectMany(a => Types.InAssembly(a).ShouldNot()
            .HaveDependencyOnAny([.. messages.Where(m => m.Key != ModuleAssemblies.ModuleOf(a.GetName().Name!)).SelectMany(m => m)])
            .GetResult().FailingTypeNames ?? []);

        Assert.Equal(known, breaches.Order(StringComparer.Ordinal));

        static bool IsMessage(Type type) => type.GetInterfaces().Any(i =>
            i == typeof(ICommand) || i.IsGenericType && (i.GetGenericTypeDefinition() == typeof(ICommand<>) || i.GetGenericTypeDefinition() == typeof(IQuery<>)));
    }

    /// <summary>The conversation core (participants, messages, notifications) knows nothing of the kinds, the branch
    /// inbox, the status rule and the care team built on it.</summary>
    [Theory]
    [InlineData("Conversations.Domain")]
    [InlineData("Conversations.Application")]
    public void TheConversationCore_DoesNotDependOnWhatIsBuiltOnIt(string layer)
    {
        Assembly assembly = ModuleAssemblies.All.Single(a => a.GetName().Name == layer);
        PredicateList core = Types.InAssembly(assembly).That().ResideInNamespace($"{layer}.Core");
        Assert.NotEmpty(core.GetTypes());

        ArchAssert.Passes(assembly, core.ShouldNot().HaveDependencyOnAny("Conversations.Domain.BranchInbox", "Conversations.Application.BranchInbox", "Diagnosis.Contracts", "Iep.Contracts").GetResult());
    }

    /// <summary>The audit of a conversation is append-only: once made, an entry offers nothing but its values.</summary>
    [Fact]
    public void AConversationAuditEntry_ExposesNoMutation()
    {
        Type entry = ModuleAssemblies.All.Single(a => a.GetName().Name == "Conversations.Domain").GetType("Conversations.Domain.Core.ConversationAuditEntry", throwOnError: true)!;
        MethodInfo[] offered = [.. entry.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(m => !m.IsPrivate)];

        Assert.NotEmpty(offered);
        Assert.All(offered, m => Assert.StartsWith("get_", m.Name, StringComparison.Ordinal));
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
