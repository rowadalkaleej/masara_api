using System.Text.Json;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Scope;
using Identity.Contracts.Audit;
using Identity.Contracts.Roles;
using Identity.Domain;
using Identity.Domain.Roles;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Permissions;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Roles;

internal sealed class ListRolesHandler(IdentityModuleDbContext db, IScopeContext scope)
    : IQueryHandler<ListRolesQuery, PageResponse<RoleListItem>>
{
    public async Task<Result<PageResponse<RoleListItem>>> HandleAsync(ListRolesQuery query, CancellationToken ct = default)
    {
        (int page, int pageSize) = PageResponse<RoleListItem>.Normalize(query.Page, query.PageSize);
        IQueryable<Role> roles = RoleRules.Visible(db, scope.CompanyId).AsNoTracking();

        if (Like.Contains(query.Search) is { } pattern)
        {
            roles = roles.Where(r =>
                EF.Functions.ILike(r.NameAr, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(r.NameEn, pattern, Like.EscapeCharacter));
        }

        if (query.Level is { } level)
        {
            Domain.Access.ScopeType scopeType = level.ToDomain();
            roles = roles.Where(r => r.Level == scopeType);
        }

        if (query.IsActive is { } active)
        {
            roles = roles.Where(r => r.IsActive == active);
        }

        roles = query.Sort switch
        {
            "-name" => roles.OrderByDescending(r => r.NameEn).ThenBy(r => r.Id),
            "level" => roles.OrderByDescending(r => r.Level == Domain.Access.ScopeType.Platform)
                .ThenByDescending(r => r.Level == Domain.Access.ScopeType.Company).ThenBy(r => r.NameEn).ThenBy(r => r.Id),
            "createdAt" => roles.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id),
            "-createdAt" => roles.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id),
            _ => roles.OrderByDescending(r => r.IsSystem).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id),
        };

        int total = await roles.CountAsync(ct);
        List<RoleListItem> items = [];
        if (PageWindow.TrySkip(page, pageSize, out int skip))
        {
            var rows = await roles.Skip(skip).Take(pageSize)
                .Select(r => new
                {
                    Role = r,
                    Users = db.Assignments.Where(a => a.RoleId == r.Id).Select(a => a.UserId).Distinct().Count(),
                    Permissions = db.RolePermissions.Count(p => p.RoleId == r.Id),
                })
                .ToListAsync(ct);
            items = [.. rows.Select(x => new RoleListItem(
                x.Role.Id, x.Role.NameAr, x.Role.NameEn, x.Role.Description, x.Role.Level.ToContract(),
                x.Role.IsSystem, x.Role.SystemKey, x.Role.IsActive, x.Users, x.Permissions))];
        }

        return new PageResponse<RoleListItem>(items, page, pageSize, total);
    }
}

internal sealed class GetRoleHandler(IdentityModuleDbContext db, IScopeContext scope) : IQueryHandler<GetRoleQuery, RoleDetails>
{
    public async Task<Result<RoleDetails>> HandleAsync(GetRoleQuery query, CancellationToken ct = default)
    {
        Role? role = await RoleRules.Visible(db, scope.CompanyId).AsNoTracking()
            .Include(r => r.Permissions)
            .SingleOrDefaultAsync(r => r.Id == query.RoleId, ct);
        return role is null ? IdentityErrors.RoleNotFound : await RoleRules.ToDetailsAsync(db, role, ct);
    }
}

internal sealed class GetPermissionCatalogHandler(PermissionCatalog catalog)
    : IQueryHandler<GetPermissionCatalogQuery, PermissionCatalogResponse>
{
    public Task<Result<PermissionCatalogResponse>> HandleAsync(GetPermissionCatalogQuery query, CancellationToken ct = default)
    {
        List<PermissionModule> modules = [.. catalog.All
            .GroupBy(p => p.Module)
            .Select(module => new PermissionModule(
                module.Key,
                "permissions.modules." + module.Key,
                [.. module.GroupBy(p => p.Group).Select(group => new PermissionGroup(
                    group.Key,
                    $"permissions.groups.{module.Key}.{group.Key}",
                    [.. group.Select(p => new PermissionItem(p.Code, PermissionCatalog.ToAccessLevel(p.MinimumLevel), p.LabelKey))]))]))];
        return Task.FromResult<Result<PermissionCatalogResponse>>(new PermissionCatalogResponse(modules));
    }
}

/// <summary>Audit rows for the role and for its permissions (one Create/Delete row per code).</summary>
internal sealed class GetRoleHistoryHandler(IdentityModuleDbContext db, IScopeContext scope)
    : IQueryHandler<GetRoleHistoryQuery, PageResponse<AuditEntry>>
{
    public async Task<Result<PageResponse<AuditEntry>>> HandleAsync(GetRoleHistoryQuery query, CancellationToken ct = default)
    {
        if (!await RoleRules.Visible(db, scope.CompanyId).AnyAsync(r => r.Id == query.RoleId, ct))
        {
            return IdentityErrors.RoleNotFound;
        }

        string id = query.RoleId.ToString();
        string permissionPrefix = id + ",";
        IQueryable<AuditLog> rows = db.AuditLogs.AsNoTracking().Where(a =>
            a.EntityName == nameof(Role) && a.EntityId == id
            || a.EntityName == nameof(RolePermission) && a.EntityId!.StartsWith(permissionPrefix));
        return await AuditPaging.PageAsync(rows, query.Page, query.PageSize, ct);
    }
}

internal static class AuditPaging
{
    public static async Task<PageResponse<AuditEntry>> PageAsync(IQueryable<AuditLog> rows, int requestedPage, int requestedSize, CancellationToken ct)
    {
        (int page, int pageSize) = PageResponse<AuditEntry>.Normalize(requestedPage, requestedSize);
        int total = await rows.CountAsync(ct);
        List<AuditLog> logs = PageWindow.TrySkip(page, pageSize, out int skip)
            ? await rows.OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id).Skip(skip).Take(pageSize).ToListAsync(ct)
            : [];
        return new PageResponse<AuditEntry>([.. logs.Select(ToEntry)], page, pageSize, total);
    }

    public static AuditEntry ToEntry(AuditLog log) => new(
        log.Id,
        log.Timestamp,
        log.Action.ToString(),
        log.EntityName,
        log.EntityId,
        log.Module,
        log.UserId,
        log.UserEmail,
        Parse(log.OldValues),
        Parse(log.NewValues),
        Parse(log.ChangedColumns) is { ValueKind: JsonValueKind.Array } columns
            ? [.. columns.EnumerateArray().Select(c => c.GetString() ?? string.Empty)]
            : []);

    private static JsonElement? Parse(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonElement.Parse(json);
}
