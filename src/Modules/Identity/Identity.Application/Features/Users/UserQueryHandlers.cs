using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using Identity.Application.Features.Roles;
using Identity.Contracts;
using Identity.Contracts.Access;
using Identity.Contracts.Audit;
using Identity.Contracts.Users;
using Identity.Domain;
using Identity.Domain.Access;
using Identity.Domain.Users;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Users;

/// <summary>Users list (BR-IAM-001): trigram-backed ILIKE on name and email, status, role and branch filters,
/// limited to the users the caller may see.</summary>
internal sealed class ListUsersHandler(IdentityModuleDbContext db, ScopeContext scope)
    : IQueryHandler<ListUsersQuery, PageResponse<UserListItem>>
{
    public async Task<Result<PageResponse<UserListItem>>> HandleAsync(ListUsersQuery query, CancellationToken ct = default)
    {
        (int page, int pageSize) = PageResponse<UserListItem>.Normalize(query.Page, query.PageSize);
        IQueryable<ApplicationUser> users = (await UserVisibility.VisibleAsync(db, scope, IdentityPermissions.UsersView, ct)).AsNoTracking();

        if (Like.Contains(query.Search) is { } pattern)
        {
            users = users.Where(u =>
                EF.Functions.ILike(u.FullName, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(u.FullNameEn!, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(u.EmployeeCode!, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(u.Email!, pattern, Like.EscapeCharacter));
        }

        if (query.IsActive is { } active)
        {
            users = users.Where(u => u.IsActive == active);
        }

        if (query.RoleId is { } roleId)
        {
            users = users.Where(u => db.Assignments.Any(a => a.UserId == u.Id && a.RoleId == roleId));
        }

        if (query.BranchId is { } branchId)
        {
            users = users.Where(u => db.Assignments.Any(a => a.UserId == u.Id && a.ScopeType == ScopeType.Branch && a.ScopeId == branchId));
        }

        // Id last, so rows with equal keys keep one order and paging never repeats or skips a user. Users who
        // never signed in sort after everyone else in both directions.
        users = query.Sort switch
        {
            "name" => users.OrderBy(u => u.FullName).ThenBy(u => u.Id),
            "-name" => users.OrderByDescending(u => u.FullName).ThenBy(u => u.Id),
            "email" => users.OrderBy(u => u.NormalizedEmail),
            "-email" => users.OrderByDescending(u => u.NormalizedEmail),
            "lastSignInAt" => users.OrderBy(u => u.LastSignInAt == null).ThenBy(u => u.LastSignInAt).ThenBy(u => u.Id),
            "-lastSignInAt" => users.OrderBy(u => u.LastSignInAt == null).ThenByDescending(u => u.LastSignInAt).ThenBy(u => u.Id),
            "createdAt" => users.OrderBy(u => u.CreatedAt).ThenBy(u => u.Id),
            _ => users.OrderByDescending(u => u.CreatedAt).ThenBy(u => u.Id),
        };

        int total = await users.CountAsync(ct);
        if (!PageWindow.TrySkip(page, pageSize, out int skip))
        {
            return PageResponse<UserListItem>.Empty(page, pageSize, total);
        }

        var rows = await users.Skip(skip).Take(pageSize)
            .Select(u => new { u.Id, u.FullName, u.Email, u.PhoneNumber, u.IsActive, Pending = u.PasswordHash == null, u.LastSignInAt, u.CreatedAt, u.FullNameEn, u.EmployeeCode, u.JobTitle })
            .ToListAsync(ct);
        Guid[] ids = [.. rows.Select(r => r.Id)];
        var roles = await (
            from a in db.Assignments.AsNoTracking()
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where ids.Contains(a.UserId)
            select new { a.UserId, r.Id, r.NameAr, r.NameEn, r.SystemKey })
            .ToListAsync(ct);

        return new PageResponse<UserListItem>(
            [.. rows.Select(r => new UserListItem(r.Id, r.FullName, r.Email ?? string.Empty, r.PhoneNumber, r.IsActive, r.Pending, r.LastSignInAt, r.CreatedAt,
                [.. roles.Where(x => x.UserId == r.Id).DistinctBy(x => x.Id).Select(x => new RoleName(x.Id, x.NameAr, x.NameEn, x.SystemKey))],
                r.FullNameEn, r.EmployeeCode, r.JobTitle))],
            page, pageSize, total);
    }
}

internal sealed class GetUserHandler(IdentityModuleDbContext db, ScopeContext scope, TimeProvider clock)
    : IQueryHandler<GetUserQuery, UserDetails>
{
    public async Task<Result<UserDetails>> HandleAsync(GetUserQuery query, CancellationToken ct = default)
    {
        ApplicationUser? user = await (await UserVisibility.VisibleAsync(db, scope, IdentityPermissions.UsersView, ct))
            .AsNoTracking().SingleOrDefaultAsync(u => u.Id == query.UserId, ct);
        return user is null ? IdentityErrors.UserNotFound : user.ToDetails(clock.GetUtcNow());
    }
}

/// <summary>Audit rows for the user's profile and status, and for their role assignments.</summary>
internal sealed class GetUserHistoryHandler(IdentityModuleDbContext db, ScopeContext scope)
    : IQueryHandler<GetUserHistoryQuery, PageResponse<AuditEntry>>
{
    public async Task<Result<PageResponse<AuditEntry>>> HandleAsync(GetUserHistoryQuery query, CancellationToken ct = default)
    {
        if (!await UserVisibility.IsVisibleAsync(db, scope, query.UserId, IdentityPermissions.UsersView, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        string id = query.UserId.ToString();
        string marker = $"{{\"UserId\":\"{id}\"}}";
        IQueryable<AuditLog> rows = db.AuditLogs.AsNoTracking().Where(a =>
            a.EntityName == nameof(ApplicationUser) && a.EntityId == id
            || a.EntityName == nameof(UserRoleAssignment) && (EF.Functions.JsonContains(a.NewValues!, marker) || EF.Functions.JsonContains(a.OldValues!, marker)));
        return await AuditPaging.PageAsync(rows, query.Page, query.PageSize, ct);
    }
}

internal sealed class ListUserSessionsHandler(IdentityModuleDbContext db, ScopeContext scope, TimeProvider clock)
    : IQueryHandler<ListUserSessionsQuery, IReadOnlyList<SessionItem>>
{
    public async Task<Result<IReadOnlyList<SessionItem>>> HandleAsync(ListUserSessionsQuery query, CancellationToken ct = default)
    {
        if (!await UserVisibility.CanManageAsync(db, scope, query.UserId, IdentityPermissions.SessionsManage, ct)
            || !await db.Users.AnyAsync(u => u.Id == query.UserId, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        IReadOnlyList<SessionItem> sessions =
            await SessionQueries.LiveSessionsAsync(db, query.UserId, currentSessionId: null, clock.GetUtcNow(), ct);
        return Result.Success(sessions);
    }
}

internal static class SessionQueries
{
    public static async Task<IReadOnlyList<SessionItem>> LiveSessionsAsync(
        IdentityModuleDbContext db, Guid userId, Guid? currentSessionId, DateTimeOffset now, CancellationToken ct)
    {
        var sessions = await db.Sessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.IdleExpiresAt > now && s.AbsoluteExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .Select(s => new { s.Id, s.CreatedAt, s.LastSeenAt, s.IdleExpiresAt, s.AbsoluteExpiresAt, s.IpAddress, s.UserAgent })
            .ToListAsync(ct);
        return [.. sessions.Select(s => new SessionItem(
            s.Id, s.CreatedAt, s.LastSeenAt, s.IdleExpiresAt < s.AbsoluteExpiresAt ? s.IdleExpiresAt : s.AbsoluteExpiresAt,
            s.IpAddress?.ToString(), s.UserAgent, s.Id == currentSessionId))];
    }
}
