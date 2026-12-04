using System.Reflection;
using NetArchTest.Rules;

namespace Architecture.Tests;

/// <summary>
/// Education keeps its stages, grades, subjects and programs in dedicated tables (plan dedicated-education-tables).
/// Only Catalog stores its definitions as generic rows, so no Education type may use those row types again.
/// </summary>
public class EducationStructureTests
{
    [Fact]
    public void Education_DoesNotUseTheGenericDefinitionRows()
    {
        string[] forbidden =
        [
            "BuildingBlocks.Definitions.ReferenceDefinition",
            "BuildingBlocks.Definitions.DefinitionLink",
            "BuildingBlocks.Definitions.DefinitionRevision",
            "BuildingBlocks.Definitions.DefinitionEngine",
        ];
        foreach (Assembly assembly in ModuleAssemblies.All.Where(a => ModuleAssemblies.ModuleOf(a.GetName().Name!) == "Education"))
        {
            ArchAssert.Passes(assembly, Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(forbidden).GetResult());
        }
    }
}
