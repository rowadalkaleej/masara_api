using System.Text.Json;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Configuration.Domain;
using Configuration.Infrastructure.Persistence;
using Configuration.Infrastructure.Settings;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Configuration.Application.Features.Settings;

/// <summary>BR-CFG-001: categories that have at least one setting, in the enum's order.</summary>
internal sealed class ListCategoriesHandler(SettingCatalog catalog) : IQueryHandler<ListCategoriesQuery, IReadOnlyList<SettingCategoryItem>>
{
    public Task<Result<IReadOnlyList<SettingCategoryItem>>> HandleAsync(ListCategoriesQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<SettingCategoryItem> items =
            [.. catalog.Entries.GroupBy(e => e.Spec.Category).OrderBy(g => g.Key).Select(g => new SettingCategoryItem(g.Key, g.Count()))];
        return Task.FromResult(Result.Success(items));
    }
}

/// <summary>General Settings (Global, platform administrators: the route requires <c>update_global</c>) and Company
/// Settings (needs <c>configuration.settings.view</c> company-wide).</summary>
internal sealed class ListSettingsHandler(ConfigurationDbContext db, SettingCatalog catalog, IScopeContext scope) : IQueryHandler<ListSettingsQuery, IReadOnlyList<SettingRow>>
{
    public async Task<Result<IReadOnlyList<SettingRow>>> HandleAsync(ListSettingsQuery query, CancellationToken ct = default)
    {
        if (query.Level == SettingLevel.Global)
        {
            bool platform = await scope.HoldsCompanyWideAsync(ConfigurationPermissions.SettingsUpdateGlobal, ct);
            return Result.Success(await SettingRows.BuildAsync(db, catalog, SettingLevel.Global, null, null, new EditRights(platform), ct));
        }

        if (query.Level != SettingLevel.Company || !await scope.HoldsCompanyWideAsync(ConfigurationPermissions.SettingsView, ct))
        {
            return Result.Failure<IReadOnlyList<SettingRow>>(ConfigurationErrors.CompanyWideOnly);
        }

        bool canEdit = await scope.HoldsCompanyWideAsync(ConfigurationPermissions.SettingsUpdateCompany, ct);
        return Result.Success(await SettingRows.BuildAsync(db, catalog, SettingLevel.Company, scope.CompanyId, null, new EditRights(canEdit), ct));
    }
}

/// <summary>Branch Settings. The scope decorator has already checked <c>configuration.settings.view</c> in the branch.</summary>
internal sealed class ListBranchSettingsHandler(ConfigurationDbContext db, SettingCatalog catalog, IScopeContext scope, IBranchDirectory branches)
    : IQueryHandler<ListBranchSettingsQuery, IReadOnlyList<SettingRow>>
{
    public async Task<Result<IReadOnlyList<SettingRow>>> HandleAsync(ListBranchSettingsQuery query, CancellationToken ct = default)
    {
        if (await branches.GetAsync(query.BranchId, ct) is not { } branch || branch.CompanyId != scope.CompanyId)
        {
            return Result.Failure<IReadOnlyList<SettingRow>>(ScopeErrors.NotFound);
        }

        bool canEdit = await scope.CanAccessBranchAsync(branch.Id, ConfigurationPermissions.SettingsManageBranchOverrides, ct);
        return Result.Success(await SettingRows.BuildAsync(db, catalog, SettingLevel.Branch, branch.CompanyId, branch.Id, new EditRights(canEdit), ct));
    }
}

/// <summary>The web shell's language, time zone and date settings for the caller's active scope. Only the
/// allow-listed <see cref="ConfigurationSettings.ShellKeys"/>, so no other setting can be read through it.</summary>
internal sealed class GetEffectiveSettingsHandler(ISettingsReader settings, IScopeContext scope)
    : IQueryHandler<GetEffectiveSettingsQuery, IReadOnlyDictionary<string, JsonElement>>
{
    public async Task<Result<IReadOnlyDictionary<string, JsonElement>>> HandleAsync(GetEffectiveSettingsQuery query, CancellationToken ct = default)
    {
        SettingScope at = scope.CompanyId == Guid.Empty ? SettingScope.Global
            : scope.ActiveBranchId is { } branchId ? SettingScope.ForBranch(scope.CompanyId, branchId)
            : SettingScope.ForCompany(scope.CompanyId);
        return Result.Success(await settings.GetManyEffectiveAsync(ConfigurationSettings.ShellKeys, at, ct));
    }
}
