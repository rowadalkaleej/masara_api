using BuildingBlocks;
using BuildingBlocks.Scope;
using Identity.Contracts.Roles;
using Identity.Domain;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Permissions;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Roles;

/// <summary>Rules shared by the role commands: catalog and level checks, delegation, visibility.</summary>
internal static class RoleRules
{
    /// <summary>Every code exists, each is allowed at <paramref name="level"/>, and the caller holds each one
    /// they add (BR-014: nobody grants more than they hold). Roles belong to the organization, so what counts is
    /// what the caller holds organization-wide, not what one branch they are working in adds.</summary>
    /// <param name="role">Null for one that is being made.</param>
    public static async Task<Result> CheckPermissionsAsync(
        PermissionCatalog catalog,
        ScopeContext scope,
        ScopeType level,
        IEnumerable<string> requested,
        IEnumerable<string> added,
        Role? role,
        CancellationToken ct)
    {
        string[] codes = [.. requested.Distinct(StringComparer.Ordinal)];
        string[] unknown = [.. codes.Where(c => !catalog.Contains(c))];
        if (unknown.Length > 0)
        {
            return IdentityErrors.UnknownPermissions(unknown);
        }

        string[] aboveLevel = [.. codes.Where(c => !PermissionCatalog.IsAllowedAt(catalog.Find(c)!, level))];
        if (aboveLevel.Length > 0)
        {
            return IdentityErrors.PermissionsAboveLevel(aboveLevel);
        }

        IReadOnlySet<string> held = await scope.PermissionsAtAsync(ScopeType.Platform, null, ct);
        return added.All(c => catalog.MayGive(held, c, role)) ? Result.Success() : IdentityErrors.DelegationExceedsScope;
    }

    /// <summary>Every role: system roles and the organization's custom roles.</summary>
    public static IQueryable<Role> Visible(IdentityModuleDbContext db) => db.Roles;

    public static Task<bool> NameTakenAsync(IdentityModuleDbContext db, Role candidate, Guid? exceptId, CancellationToken ct) =>
        db.Roles.AnyAsync(
            r => r.Id != exceptId
                && r.NormalizedName == candidate.NormalizedName,
            ct);

    public static async Task<RoleDetails> ToDetailsAsync(IdentityModuleDbContext db, Role role, CancellationToken ct)
    {
        int users = await db.Assignments.Where(a => a.RoleId == role.Id).Select(a => a.UserId).Distinct().CountAsync(ct);
        return new RoleDetails(
            role.Id,
            role.NameAr,
            role.NameEn,
            role.Description,
            role.Level.ToContract(),
            role.IsSystem,
            role.SystemKey,
            role.IsActive,
            IsEditable: !role.IsPlatformAdministrator && !role.IsOrganizationAdministrator,
            [.. role.PermissionCodes.Order(StringComparer.Ordinal)],
            users,
            role.CreatedAt,
            role.Version);
    }
}
