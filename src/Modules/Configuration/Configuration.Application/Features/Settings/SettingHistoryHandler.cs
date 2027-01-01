using System.Text.Json;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Configuration.Domain.Settings;
using Configuration.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Configuration.Application.Features.Settings;

/// <summary>Settings History: filters combine; branch holders see only their branches' rows plus Global.
/// Three queries per page (count, rows, then names of the page's users and branches).</summary>
internal sealed class ListSettingHistoryHandler(
    ConfigurationDbContext db, IScopeContext scope, IBranchDirectory branches, IUserDirectory users)
    : IQueryHandler<ListSettingHistoryQuery, PageResponse<SettingChangeItem>>
{
    public async Task<Result<PageResponse<SettingChangeItem>>> HandleAsync(ListSettingHistoryQuery query, CancellationToken ct = default)
    {
        (int page, int pageSize) = PageResponse<SettingChangeItem>.Normalize(query.Page, query.PageSize);
        IQueryable<SettingChange> rows = db.Changes.AsNoTracking();

        if (!await scope.HoldsOrganizationWideAsync(ConfigurationPermissions.HistoryView, ct))
        {
            List<Guid> mine = [.. await scope.GetAccessibleBranchIdsAsync(ConfigurationPermissions.HistoryView, ct)];
            rows = rows.Where(c => c.ScopeLevel != ScopeLevel.Branch || mine.Contains(c.ScopeId!.Value));
        }

        if (!string.IsNullOrWhiteSpace(query.Key))
        {
            rows = rows.Where(c => c.DefinitionKey == query.Key);
        }

        if (query.Category is { } category)
        {
            string name = category.ToString();
            rows = rows.Where(c => c.Category == name);
        }

        if (query.Level is { } level)
        {
            var stored = (ScopeLevel)(int)level;
            rows = rows.Where(c => c.ScopeLevel == stored);
        }

        if (query.BranchId is { } branchId)
        {
            rows = rows.Where(c => c.ScopeLevel == ScopeLevel.Branch && c.ScopeId == branchId);
        }

        if (query.UserId is { } userId)
        {
            rows = rows.Where(c => c.ChangedBy == userId);
        }

        if (query.From is { } from)
        {
            rows = rows.Where(c => c.ChangedAt >= from);
        }

        if (query.To is { } to)
        {
            rows = rows.Where(c => c.ChangedAt < to);
        }

        int total = await rows.CountAsync(ct);
        if (!PageWindow.TrySkip(page, pageSize, out int skip))
        {
            return PageResponse<SettingChangeItem>.Empty(page, pageSize, total);
        }

        List<SettingChange> list = await rows.OrderByDescending(c => c.ChangedAt).ThenByDescending(c => c.Id)
            .Skip(skip).Take(pageSize).ToListAsync(ct);

        var branchById = (await branches.GetManyAsync(
            list.Where(c => c.ScopeLevel == ScopeLevel.Branch).Select(c => c.ScopeId!.Value).Distinct(), ct)).ToDictionary(b => b.Id);
        var userById = (await users.GetManyAsync(
            list.Where(c => c.ChangedBy is not null).Select(c => c.ChangedBy!.Value).Distinct(), ct)).ToDictionary(u => u.Id);

        return new PageResponse<SettingChangeItem>([.. list.Select(c =>
        {
            BranchSummary? branch = c.ScopeLevel == ScopeLevel.Branch ? branchById.GetValueOrDefault(c.ScopeId!.Value) : null;
            UserSummary? user = c.ChangedBy is { } by ? userById.GetValueOrDefault(by) : null;
            return new SettingChangeItem(
                c.Id, c.DefinitionKey, "settings." + c.DefinitionKey + ".label",
                Enum.TryParse(c.Category, out SettingCategory parsed) ? parsed : null,
                (SettingLevel)(int)c.ScopeLevel, c.ScopeId, branch?.Code, branch?.NameAr, branch?.NameEn,
                (SettingChangeKind)(int)c.ChangeType, Parse(c.OldValue), Parse(c.NewValue), c.Masked,
                c.ChangedBy, user?.FullName, user?.FullNameEn, c.ChangedByEmail ?? user?.Email, c.ChangedAt);
        })], page, pageSize, total);
    }

    private static JsonElement? Parse(string? json) => json is null ? null : JsonElement.Parse(json);
}
