using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Scope;
using Identity.Contracts.Audit;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts;
using Organization.Contracts.Branches;
using Organization.Domain;
using Organization.Domain.Branches;
using Organization.Infrastructure.Persistence;
using SharedKernel;

namespace Organization.Application.Features.Branches;

/// <summary>Sets or clears the branch manager (BR-ORG-003). The user must exist and be active; no role is
/// granted, and the response says whether they hold one there so the screen can warn (decision D1).</summary>
internal sealed class SetBranchManagerHandler(OrganizationDbContext db, IUserDirectory users, TimeProvider clock)
    : ICommandHandler<SetBranchManagerCommand, BranchDetails>
{
    public async Task<Result<BranchDetails>> HandleAsync(SetBranchManagerCommand command, CancellationToken ct = default)
    {
        if (await db.FindAsync(command.BranchId, ct) is not { } branch)
        {
            return OrganizationErrors.BranchNotFound;
        }

        if (command.ExpectedVersion is { } expected && expected != branch.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (command.UserId is { } userId && await users.GetAsync(userId, ct) is not { IsActive: true })
        {
            return OrganizationErrors.ManagerInvalid;
        }

        Guid? previous = branch.SetManager(command.UserId);
        if (previous != command.UserId)
        {
            db.Outbox().Enqueue(new BranchManagerChanged(Guid.CreateVersion7(), clock.GetUtcNow(), branch.Id, previous, command.UserId));
            await db.SaveChangesAsync(ct);
        }

        return await branch.ToDetailsAsync(users, ct);
    }
}

internal sealed class ListBranchUsersHandler(IUserDirectory users) : IQueryHandler<ListBranchUsersQuery, PageResponse<BranchUser>>
{
    public async Task<Result<PageResponse<BranchUser>>> HandleAsync(ListBranchUsersQuery query, CancellationToken ct = default) =>
        await users.SearchUsersInBranchAsync(query.BranchId, query.Search, query.Page, query.PageSize, ct);
}

/// <summary>Reads the shared audit trail through this module's own context (BR-ORG-004).</summary>
internal sealed class ListBranchHistoryHandler(OrganizationDbContext db) : IQueryHandler<ListBranchHistoryQuery, PageResponse<AuditEntry>>
{
    public async Task<Result<PageResponse<AuditEntry>>> HandleAsync(ListBranchHistoryQuery query, CancellationToken ct = default)
    {
        string id = query.BranchId.ToString();
        IQueryable<AuditLog> rows = db.Set<AuditLog>().AsNoTracking().Where(a => a.EntityName == nameof(Branch) && a.EntityId == id);
        (int page, int pageSize) = PageResponse<AuditEntry>.Normalize(query.Page, query.PageSize);
        int total = await rows.CountAsync(ct);
        List<AuditLog> logs = PageWindow.TrySkip(page, pageSize, out int skip)
            ? await rows.OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id).Skip(skip).Take(pageSize).ToListAsync(ct)
            : [];
        return new PageResponse<AuditEntry>([.. logs.Select(ToEntry)], page, pageSize, total);
    }

    private static AuditEntry ToEntry(AuditLog log) => new(
        log.Id, log.Timestamp, log.Action.ToString(), log.EntityName, log.EntityId, log.Module, log.UserId, log.UserEmail,
        Parse(log.OldValues), Parse(log.NewValues),
        Parse(log.ChangedColumns) is { ValueKind: JsonValueKind.Array } columns
            ? [.. columns.EnumerateArray().Select(c => c.GetString() ?? string.Empty)]
            : []);

    private static JsonElement? Parse(string? json) => string.IsNullOrWhiteSpace(json) ? null : JsonElement.Parse(json);
}

internal sealed class GetOrganizationOverviewHandler(OrganizationDbContext db, IScopeContext scope, IUserDirectory users, ICurrentUser currentUser)
    : IQueryHandler<GetOrganizationOverviewQuery, OrganizationOverview>
{
    public async Task<Result<OrganizationOverview>> HandleAsync(GetOrganizationOverviewQuery query, CancellationToken ct = default)
    {
        if (!await scope.HoldsOrganizationWideAsync(OrganizationPermissions.BranchesView, ct))
        {
            return OrganizationErrors.OverviewOrganizationWideOnly;
        }

        var branches = await db.Branches.AsNoTracking()
            .OrderBy(b => b.Code)
            .Select(b => new { b.Id, b.Code, b.NameAr, b.NameEn, b.City, b.IsActive, b.ManagerUserId })
            .ToListAsync(ct);
        IReadOnlyDictionary<Guid, int> counts = await users.CountUsersByBranchAsync(branches.Select(b => b.Id), ct);
        var managers = (await users.GetManyAsync(branches.Where(b => b.ManagerUserId != null).Select(b => b.ManagerUserId!.Value), ct))
            .ToDictionary(u => u.Id, u => u.FullName);

        List<OverviewBranch> rows = [.. branches.Select(b => new OverviewBranch(
            b.Id, b.Code, b.NameAr, b.NameEn, b.City, b.IsActive,
            b.ManagerUserId is { } m && managers.TryGetValue(m, out string? name) ? name : null,
            counts.TryGetValue(b.Id, out int n) ? n : 0))];

        int staff = await users.CountUsersInBranchesAsync(branches.Select(b => b.Id), ct);
        return new OrganizationOverview(rows.Count, rows.Count(r => r.IsActive), staff, rows, await SupervisionAsync(rows, ct));
    }

    private async Task<OverviewSupervision?> SupervisionAsync(List<OverviewBranch> branches, CancellationToken ct)
    {
        if (currentUser.UserId is not { } me || !await users.HoldsAdministratorRoleAsync(me, ct))
        {
            return null;
        }

        Guid[] active = [.. branches.Where(b => b.IsActive).Select(b => b.Id)];
        IReadOnlySet<Guid> supervised = await users.GetBranchesWithSupervisorAsync(active, ct);
        IReadOnlySet<Guid> waiting = await users.GetBranchesWithWaitingAppointmentAsync(active, ct);
        return new OverviewSupervision(
            (await users.GetHeadSupervisorsAsync(ct)).Count > 0, [.. active.Where(b => !supervised.Contains(b))], [.. active.Where(waiting.Contains)]);
    }
}
