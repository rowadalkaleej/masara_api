using System.Reflection;
using NetArchTest.Rules;

namespace Architecture.Tests;

internal static class ArchAssert
{
    public static void Passes(Assembly assembly, TestResult result) =>
        Assert.True(
            result.IsSuccessful,
            $"{assembly.GetName().Name}: " + string.Join(", ", result.FailingTypeNames ?? []));
}
