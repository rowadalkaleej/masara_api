using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Behaviors;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Configuration.Domain;
using Configuration.Infrastructure.Persistence;
using Configuration.Infrastructure.Settings;
using Identity.Contracts.Users;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Configuration.Application.Features.Settings;

/// <summary>Global (route: <c>update_global</c>) or company (<c>update_company</c>, held company-wide) values.</summary>
internal sealed class SetSettingHandler(
    ConfigurationDbContext db, SettingCatalog catalog, SettingsCache cache, IBranchDirectory branches,
    ICurrentUser currentUser, IUserDirectory users, AfterCommit afterCommit, TimeProvider clock, IScopeContext scope)
    : ICommandHandler<SetSettingCommand, SettingRow>
{
    public async Task<Result<SettingRow>> HandleAsync(SetSettingCommand command, CancellationToken ct = default) =>
        await CompanyLevelTarget.ResolveAsync(scope, command.Level, ct) is { IsSuccess: true } target
            ? await SettingWrites.ApplyAsync(new(db, catalog, cache, branches, currentUser, users, afterCommit, clock),
                command.Key, target.Value, command.Value, command.ExpectedVersion, ct)
            : Result.Failure<SettingRow>(ConfigurationErrors.CompanyWideOnly);
}

internal sealed class RemoveSettingHandler(
    ConfigurationDbContext db, SettingCatalog catalog, SettingsCache cache, IBranchDirectory branches,
    ICurrentUser currentUser, IUserDirectory users, AfterCommit afterCommit, TimeProvider clock, IScopeContext scope)
    : ICommandHandler<RemoveSettingCommand, SettingRow>
{
    public async Task<Result<SettingRow>> HandleAsync(RemoveSettingCommand command, CancellationToken ct = default)
    {
        if (command.Level != SettingLevel.Company)
        {
            return Result.Failure<SettingRow>(ConfigurationErrors.NotOverridable);
        }

        return await CompanyLevelTarget.ResolveAsync(scope, command.Level, ct) is { IsSuccess: true } target
            ? await SettingWrites.ApplyAsync(new(db, catalog, cache, branches, currentUser, users, afterCommit, clock),
                command.Key, target.Value, null, null, ct)
            : Result.Failure<SettingRow>(ConfigurationErrors.CompanyWideOnly);
    }
}

/// <summary>Branch overrides. The scope decorator has already checked <c>manage_branch_overrides</c> in the branch.</summary>
internal sealed class SetBranchSettingHandler(
    ConfigurationDbContext db, SettingCatalog catalog, SettingsCache cache, IBranchDirectory branches,
    ICurrentUser currentUser, IUserDirectory users, AfterCommit afterCommit, TimeProvider clock, IScopeContext scope)
    : ICommandHandler<SetBranchSettingCommand, SettingRow>
{
    public async Task<Result<SettingRow>> HandleAsync(SetBranchSettingCommand command, CancellationToken ct = default) =>
        await branches.GetAsync(command.BranchId, ct) is { } branch && branch.CompanyId == scope.CompanyId
            ? await SettingWrites.ApplyAsync(new(db, catalog, cache, branches, currentUser, users, afterCommit, clock),
                command.Key, new WriteTarget(SettingLevel.Branch, branch.CompanyId, branch.Id), command.Value, command.ExpectedVersion, ct)
            : Result.Failure<SettingRow>(ScopeErrors.NotFound);
}

internal sealed class RemoveBranchSettingHandler(
    ConfigurationDbContext db, SettingCatalog catalog, SettingsCache cache, IBranchDirectory branches,
    ICurrentUser currentUser, IUserDirectory users, AfterCommit afterCommit, TimeProvider clock, IScopeContext scope)
    : ICommandHandler<RemoveBranchSettingCommand, SettingRow>
{
    public async Task<Result<SettingRow>> HandleAsync(RemoveBranchSettingCommand command, CancellationToken ct = default) =>
        await branches.GetAsync(command.BranchId, ct) is { } branch && branch.CompanyId == scope.CompanyId
            ? await SettingWrites.ApplyAsync(new(db, catalog, cache, branches, currentUser, users, afterCommit, clock),
                command.Key, new WriteTarget(SettingLevel.Branch, branch.CompanyId, branch.Id), null, null, ct)
            : Result.Failure<SettingRow>(ScopeErrors.NotFound);
}

/// <summary>Global needs nothing more than the route's <c>update_global</c>; Company needs <c>update_company</c>
/// held company-wide, not through a branch role.</summary>
internal static class CompanyLevelTarget
{
    public static async Task<Result<WriteTarget>> ResolveAsync(IScopeContext scope, SettingLevel level, CancellationToken ct) => level switch
    {
        SettingLevel.Global => new WriteTarget(SettingLevel.Global, null, null),
        SettingLevel.Company when scope.CompanyId != Guid.Empty
            && await scope.HoldsCompanyWideAsync(ConfigurationPermissions.SettingsUpdateCompany, ct)
            => new WriteTarget(SettingLevel.Company, scope.CompanyId, null),
        _ => Result.Failure<WriteTarget>(ConfigurationErrors.CompanyWideOnly),
    };
}

/// <summary>The sign-in page's language (decision D1), at the company's scope. Nothing else.</summary>
internal sealed class GetPublicSettingsHandler(ISettingsReader settings, ICompanyDirectory companies)
    : IQueryHandler<GetPublicSettingsQuery, IReadOnlyDictionary<string, JsonElement>>
{
    public async Task<Result<IReadOnlyDictionary<string, JsonElement>>> HandleAsync(GetPublicSettingsQuery query, CancellationToken ct = default)
    {
        SettingScope at = await companies.GetDefaultAsync(ct) is { } company ? SettingScope.ForCompany(company.Id) : SettingScope.Global;
        return Result.Success(await settings.GetManyEffectiveAsync([ConfigurationSettings.DefaultLanguage], at, ct));
    }
}
