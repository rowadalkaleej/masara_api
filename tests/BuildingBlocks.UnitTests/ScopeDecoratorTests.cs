using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;

namespace BuildingBlocks.UnitTests;

public class ScopeDecoratorTests
{
    private static readonly Guid Riyadh = Guid.CreateVersion7();
    private static readonly Guid Dammam = Guid.CreateVersion7();

    [Fact]
    public async Task BranchScopedQuery_InAnAccessibleBranch_ReachesTheHandler()
    {
        using ServiceProvider provider = BuildProvider(new FakeScope((Riyadh, GetThingInBranch.Permission)));
        CallLog log = provider.GetRequiredService<CallLog>();

        Result<string> result = await Resolve(provider).HandleAsync(new GetThingInBranch(Riyadh));

        Assert.True(result.IsSuccess);
        Assert.Equal(1, log.Calls);
    }

    [Fact]
    public async Task BranchScopedQuery_OutsideTheCallersBranches_Is404AndNeverReachesTheHandler()
    {
        using ServiceProvider provider = BuildProvider(new FakeScope((Riyadh, GetThingInBranch.Permission)));
        CallLog log = provider.GetRequiredService<CallLog>();

        Result<string> result = await Resolve(provider).HandleAsync(new GetThingInBranch(Dammam));

        Assert.True(result.IsFailure);
        Assert.Equal(404, result.Error.Status);
        Assert.Equal("common.not_found", result.Error.Code);
        Assert.Equal(0, log.Calls);
    }

    [Fact]
    public async Task BranchScopedQuery_InTheBranchButWithoutThePermission_Is404()
    {
        using ServiceProvider provider = BuildProvider(new FakeScope((Riyadh, "test.other.view")));

        Result<string> result = await Resolve(provider).HandleAsync(new GetThingInBranch(Riyadh));

        Assert.Equal(404, result.Error.Status);
    }

    [Fact]
    public async Task ActiveBranchMessage_ForAnInactiveBranch_Is409AndNeverReachesTheHandler()
    {
        using ServiceProvider provider = BuildProvider(new FakeScope((Riyadh, GetThingInBranch.Permission)) { Inactive = [Riyadh] });
        CallLog log = provider.GetRequiredService<CallLog>();

        Result<string> result = await provider.GetRequiredService<IQueryHandler<DoThingInActiveBranch, string>>()
            .HandleAsync(new DoThingInActiveBranch(Riyadh));

        Assert.Equal(409, result.Error.Status);
        Assert.Equal("organization.branch.inactive", result.Error.Code);
        Assert.Equal(0, log.Calls);
    }

    [Fact]
    public async Task ActiveBranchMessage_ForAnActiveBranch_ReachesTheHandler_AndOutsideTheBranchIsStill404()
    {
        using ServiceProvider provider = BuildProvider(new FakeScope((Riyadh, GetThingInBranch.Permission)) { Inactive = [Dammam] });
        IQueryHandler<DoThingInActiveBranch, string> handler = provider.GetRequiredService<IQueryHandler<DoThingInActiveBranch, string>>();

        Assert.True((await handler.HandleAsync(new DoThingInActiveBranch(Riyadh))).IsSuccess);
        Assert.Equal(404, (await handler.HandleAsync(new DoThingInActiveBranch(Dammam))).Error.Status);
    }

    [Fact]
    public async Task UnscopedQuery_PassesThroughWithoutAScopeCheck()
    {
        using ServiceProvider provider = BuildProvider(new FakeScope());

        Result<int> result = await provider.GetRequiredService<IQueryHandler<CountThings, int>>().HandleAsync(new CountThings());

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void DefaultScopeContext_DeniesEverything()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<CallLog>();
        services.AddModuleCqrs<TestDbContext>(typeof(ScopeDecoratorTests).Assembly);
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.IsType<DenyAllScopeContext>(scope.ServiceProvider.GetRequiredService<IScopeContext>());
    }

    private static IQueryHandler<GetThingInBranch, string> Resolve(IServiceProvider provider) =>
        provider.GetRequiredService<IQueryHandler<GetThingInBranch, string>>();

    private static ServiceProvider BuildProvider(IScopeContext scope)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<CallLog>();
        services.AddSingleton(scope);
        services.AddModuleCqrs<TestDbContext>(typeof(ScopeDecoratorTests).Assembly);
        return services.BuildServiceProvider();
    }
}

[RequiresPermission(Permission)]
public sealed record GetThingInBranch(Guid BranchId) : IQuery<string>, IBranchScoped
{
    public const string Permission = "test.things.view";
}

public sealed record CountThings : IQuery<int>;

[RequiresPermission(GetThingInBranch.Permission)]
public sealed record DoThingInActiveBranch(Guid BranchId) : IQuery<string>, IRequiresActiveBranch;

internal sealed class DoThingInActiveBranchHandler(CallLog log) : IQueryHandler<DoThingInActiveBranch, string>
{
    public Task<Result<string>> HandleAsync(DoThingInActiveBranch query, CancellationToken ct = default)
    {
        log.Calls++;
        return Task.FromResult(Result.Success("done"));
    }
}

internal sealed class GetThingInBranchHandler(CallLog log) : IQueryHandler<GetThingInBranch, string>
{
    public Task<Result<string>> HandleAsync(GetThingInBranch query, CancellationToken ct = default)
    {
        log.Calls++;
        return Task.FromResult(Result.Success("thing"));
    }
}

internal sealed class CountThingsHandler : IQueryHandler<CountThings, int>
{
    public Task<Result<int>> HandleAsync(CountThings query, CancellationToken ct = default) =>
        Task.FromResult(Result.Success(3));
}

internal sealed class CallLog
{
    public int Calls { get; set; }
}

internal sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options);

/// <summary>Grants exactly the listed (branch, permission) pairs.</summary>
internal sealed class FakeScope(params (Guid Branch, string Permission)[] grants) : IScopeContext
{
    public Guid CompanyId => Guid.Empty;

    public Guid? ActiveBranchId => null;

    public Task<IReadOnlySet<string>> GetPermissionsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlySet<string>>(grants.Select(g => g.Permission).ToHashSet());

    public Task<bool> CanAccessBranchAsync(Guid branchId, string? permission, CancellationToken ct = default) =>
        Task.FromResult(grants.Any(g => g.Branch == branchId && (permission is null || g.Permission == permission)));

    public Task<IReadOnlySet<Guid>> GetAccessibleBranchIdsAsync(string permission, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlySet<Guid>>(grants.Where(g => g.Permission == permission).Select(g => g.Branch).ToHashSet());

    /// <summary>Branches that exist but are deactivated.</summary>
    public HashSet<Guid> Inactive { get; init; } = [];

    public Task<bool> HoldsCompanyWideAsync(string permission, CancellationToken ct = default) => Task.FromResult(false);

    public Task<bool> IsBranchActiveAsync(Guid branchId, CancellationToken ct = default) => Task.FromResult(!Inactive.Contains(branchId));
}
