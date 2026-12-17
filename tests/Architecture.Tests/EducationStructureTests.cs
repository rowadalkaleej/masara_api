using System.Reflection;
using NetArchTest.Rules;

namespace Architecture.Tests;

/// <summary>
/// Education keeps its stages, grades, subjects, specializations and programs in dedicated tables (plan
/// dedicated-education-tables, Diagnosis v2 step 1), so no Education type may use the generic definition rows again.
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
