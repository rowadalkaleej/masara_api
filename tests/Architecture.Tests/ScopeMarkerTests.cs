using System.Reflection;
using BuildingBlocks.Scope;

namespace Architecture.Tests;

/// <summary>
/// Every command or query that names a branch is scope-checked: it implements <see cref="IBranchScoped"/>
/// and declares the permission it is checked against. The same check runs at start-up; this test catches it
/// before a host is ever built.
/// </summary>
public class ScopeMarkerTests
{
    [Fact]
    public void EveryMessageWithABranchId_IsBranchScopedWithAPermission()
    {
        IEnumerable<Type> messages = ModuleAssemblies.WithSuffix(".Contracts").SelectMany(ScopeRegistrationCheck.MessageTypesIn);

        IReadOnlyList<string> problems = ScopeRegistrationCheck.FindProblems(messages);

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void PermissionCodes_AreLowercaseDottedAndPrefixedByTheirModule()
    {
        foreach (Assembly contracts in ModuleAssemblies.WithSuffix(".Contracts"))
        {
            string moduleName = ModuleAssemblies.ModuleOf(contracts.GetName().Name!);
            string module = moduleName.ToLowerInvariant();
            Type? permissions = contracts.GetTypes().SingleOrDefault(t => t.Name == moduleName + "Permissions");
            Assert.NotNull(permissions);

            var all = (IReadOnlyList<BuildingBlocks.PermissionDefinition>)permissions.GetProperty("All")!.GetValue(null)!;
            foreach (BuildingBlocks.PermissionDefinition permission in all)
            {
                Assert.Matches(@"^[a-z]+(\.[a-z_]+)+$", permission.Code);
                Assert.Equal(module, permission.Module);
            }
        }
    }
}
