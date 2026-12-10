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

/// <summary>Global values (the route requires <c>update_global</c>).</summary>
internal sealed class SetSettingHandler(
    ConfigurationDbContext db, SettingCatalog catalog, SettingsCache cache, IBranchDirectory branches,
    ICurrentUser currentUser, IUserDirectory users, AfterCommit afterCommit, TimeProvider clock)
    : ICommandHandler<SetSettingCommand, SettingRow>
{
    public Task<Result<SettingRow>> HandleAsync(SetSettingCommand command, CancellationToken ct = default) =>
        SettingWrites.ApplyAsync(new(db, catalog, cache, branches, currentUser, users, afterCommit, clock),
            command.Key, WriteTarget.Global, command.Value, command.ExpectedVersion, ct);
}

/// <summary>Branch overrides. The scope decorator has already checked <c>manage_branch_overrides</c> in the branch.</summary>
internal sealed class SetBranchSettingHandler(
    ConfigurationDbContext db, SettingCatalog catalog, SettingsCache cache, IBranchDirectory branches,
    ICurrentUser currentUser, IUserDirectory users, AfterCommit afterCommit, TimeProvider clock)
    : ICommandHandler<SetBranchSettingCommand, SettingRow>
{
    public async Task<Result<SettingRow>> HandleAsync(SetBranchSettingCommand command, CancellationToken ct = default) =>
        await branches.GetAsync(command.BranchId, ct) is { } branch
            ? await SettingWrites.ApplyAsync(new(db, catalog, cache, branches, currentUser, users, afterCommit, clock),
                command.Key, new WriteTarget(SettingLevel.Branch, branch.Id), command.Value, command.ExpectedVersion, ct)
            : Result.Failure<SettingRow>(ScopeErrors.NotFound);
}

internal sealed class RemoveBranchSettingHandler(
    ConfigurationDbContext db, SettingCatalog catalog, SettingsCache cache, IBranchDirectory branches,
    ICurrentUser currentUser, IUserDirectory users, AfterCommit afterCommit, TimeProvider clock)
    : ICommandHandler<RemoveBranchSettingCommand, SettingRow>
{
    public async Task<Result<SettingRow>> HandleAsync(RemoveBranchSettingCommand command, CancellationToken ct = default) =>
        await branches.GetAsync(command.BranchId, ct) is { } branch
            ? await SettingWrites.ApplyAsync(new(db, catalog, cache, branches, currentUser, users, afterCommit, clock),
                command.Key, new WriteTarget(SettingLevel.Branch, branch.Id), null, null, ct)
            : Result.Failure<SettingRow>(ScopeErrors.NotFound);
}

/// <summary>The sign-in page's language (decision D1), at the Global level. Nothing else.</summary>
internal sealed class GetPublicSettingsHandler(ISettingsReader settings)
    : IQueryHandler<GetPublicSettingsQuery, IReadOnlyDictionary<string, JsonElement>>
{
    public async Task<Result<IReadOnlyDictionary<string, JsonElement>>> HandleAsync(GetPublicSettingsQuery query, CancellationToken ct = default) =>
        Result.Success(await settings.GetManyEffectiveAsync([ConfigurationSettings.DefaultLanguage], SettingScope.Global, ct));
}
