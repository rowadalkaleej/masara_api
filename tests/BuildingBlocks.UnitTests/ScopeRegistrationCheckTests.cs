using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace BuildingBlocks.UnitTests;

public class ScopeRegistrationCheckTests
{
    [Fact]
    public void MessageWithBranchId_ButNoMarker_IsReported()
    {
        IReadOnlyList<string> problems = ScopeRegistrationCheck.FindProblems([typeof(UnmarkedBranchQuery)]);

        Assert.Contains(problems, p => p.Contains(nameof(UnmarkedBranchQuery), StringComparison.Ordinal));
    }

    [Fact]
    public void ScopedMessage_WithoutRequiresPermission_IsReported()
    {
        IReadOnlyList<string> problems = ScopeRegistrationCheck.FindProblems([typeof(ScopedWithoutPermission)]);

        Assert.Contains(problems, p => p.Contains("[RequiresPermission]", StringComparison.Ordinal));
    }

    [Fact]
    public void CorrectlyMarkedAndUnscopedMessages_PassTheCheck() =>
        Assert.Empty(ScopeRegistrationCheck.FindProblems([typeof(GetThingInBranch), typeof(CountThings)]));

    [Fact]
    public void ThrowIfInvalid_FailsStartUp() =>
        Assert.Throws<InvalidOperationException>(() => ScopeRegistrationCheck.ThrowIfInvalid([typeof(UnmarkedBranchQuery)]));

    // No handlers on purpose: these must never be registered by AddModuleCqrs in the other tests.
    private sealed record UnmarkedBranchQuery(Guid BranchId) : IQuery<string>;

    private sealed record ScopedWithoutPermission(Guid BranchId) : IQuery<string>, IBranchScoped;
}
