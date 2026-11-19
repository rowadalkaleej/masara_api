using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Identity.Contracts.Roles;
using Identity.Domain;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.SecurityEvents;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Permissions;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SecurityEvents;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Roles;

/// <summary>A company role (decision D5), at Company or Branch level, with an initial permission set.</summary>
internal sealed class CreateRoleHandler(
    IdentityModuleDbContext db,
    IScopeContext scope,
    ICurrentUser currentUser,
    PermissionCatalog catalog,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<CreateRoleCommand, RoleDetails>
{
    public async Task<Result<RoleDetails>> HandleAsync(CreateRoleCommand command, CancellationToken ct = default)
    {
        ScopeType level = command.Level.ToDomain();
        Result allowed = await RoleRules.CheckPermissionsAsync(catalog, scope, level, command.Permissions, command.Permissions, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var role = Role.CreateCustom(scope.CompanyId, command.NameAr, command.NameEn, command.Description, level, currentUser.UserId, clock.GetUtcNow());
        if (await RoleRules.NameTakenAsync(db, role, null, ct))
        {
            return IdentityErrors.RoleNameTaken;
        }

        PermissionDiff diff = role.ReplacePermissions(command.Permissions);
        db.Roles.Add(role);
        events.Record(SecurityEventType.RoleCreated, scopeType: ScopeType.Company, scopeId: scope.CompanyId,
            details: new { roleId = role.Id, level = level.ToString(), added = diff.Added });
        await db.SaveChangesAsync(ct);
        return await RoleRules.ToDetailsAsync(db, role, ct);
    }
}

/// <summary>Names and description of a custom role. System role names are fixed.</summary>
internal sealed class UpdateRoleHandler(
    IdentityModuleDbContext db,
    IScopeContext scope,
    SecurityEventWriter events) : ICommandHandler<UpdateRoleCommand, RoleDetails>
{
    public async Task<Result<RoleDetails>> HandleAsync(UpdateRoleCommand command, CancellationToken ct = default)
    {
        Role? role = await RoleRules.Visible(db, scope.CompanyId).Include(r => r.Permissions)
            .SingleOrDefaultAsync(r => r.Id == command.RoleId, ct);
        if (role is null)
        {
            return IdentityErrors.RoleNotFound;
        }

        if (command.ExpectedVersion is { } expected && expected != role.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (role.IsSystem)
        {
            return IdentityErrors.SystemRoleLocked;
        }

        role.Rename(command.NameAr, command.NameEn, command.Description);
        if (await RoleRules.NameTakenAsync(db, role, role.Id, ct))
        {
            return IdentityErrors.RoleNameTaken;
        }

        events.Record(SecurityEventType.RoleUpdated, scopeType: ScopeType.Company, scopeId: scope.CompanyId,
            details: new { roleId = role.Id });
        await db.SaveChangesAsync(ct);
        return await RoleRules.ToDetailsAsync(db, role, ct);
    }
}

/// <summary>Full replace of a role's permissions (BR-IAM-004). The diff is written to the security log, each
/// row change to the audit log, and every user holding the role gets the change on their next request.</summary>
internal sealed class ReplaceRolePermissionsHandler(
    IdentityModuleDbContext db,
    IScopeContext scope,
    PermissionCatalog catalog,
    AccessStamps stamps,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<ReplaceRolePermissionsCommand, RoleDetails>
{
    public async Task<Result<RoleDetails>> HandleAsync(ReplaceRolePermissionsCommand command, CancellationToken ct = default)
    {
        Role? role = await RoleRules.Visible(db, scope.CompanyId).Include(r => r.Permissions)
            .SingleOrDefaultAsync(r => r.Id == command.RoleId, ct);
        if (role is null)
        {
            return IdentityErrors.RoleNotFound;
        }

        if (command.ExpectedVersion is { } expected && expected != role.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        // The two administrator roles always hold everything at their level (re-synced at start-up), so their
        // permissions are not edited by hand.
        if (role.IsPlatformAdministrator || role.IsCompanyAdministrator)
        {
            return IdentityErrors.SystemRoleLocked;
        }

        IReadOnlySet<string> current = role.PermissionCodes;
        string[] added = [.. command.Permissions.Where(c => !current.Contains(c))];
        Result allowed = await RoleRules.CheckPermissionsAsync(catalog, scope, role.Level, command.Permissions, added, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        PermissionDiff diff = role.ReplacePermissions(command.Permissions, clock.GetUtcNow());
        if (!diff.IsEmpty)
        {
            events.Record(SecurityEventType.RolePermissionsChanged, scopeType: ScopeType.Company, scopeId: scope.CompanyId,
                details: new { roleId = role.Id, added = diff.Added, removed = diff.Removed });
            await db.SaveChangesAsync(ct);
            await stamps.BumpUsersOfRoleAsync(role.Id, ct);
        }

        return await RoleRules.ToDetailsAsync(db, role, ct);
    }
}

internal sealed class DeactivateRoleHandler(
    IdentityModuleDbContext db,
    IScopeContext scope,
    ICurrentUser currentUser,
    AccessStamps stamps,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<DeactivateRoleCommand>
{
    public async Task<Result> HandleAsync(DeactivateRoleCommand command, CancellationToken ct = default)
    {
        Role? role = await RoleRules.Visible(db, scope.CompanyId).SingleOrDefaultAsync(r => r.Id == command.RoleId, ct);
        if (role is null)
        {
            return IdentityErrors.RoleNotFound;
        }

        if (role.IsPlatformAdministrator || role.IsCompanyAdministrator)
        {
            return IdentityErrors.RoleCannotBeDeactivated;
        }

        if (!role.IsActive)
        {
            return Result.Success();
        }

        role.Deactivate(currentUser.UserId, clock.GetUtcNow());
        events.Record(SecurityEventType.RoleDeactivated, scopeType: ScopeType.Company, scopeId: scope.CompanyId,
            details: new { roleId = role.Id });
        await db.SaveChangesAsync(ct);
        await stamps.BumpUsersOfRoleAsync(role.Id, ct);
        return Result.Success();
    }
}

internal sealed class ActivateRoleHandler(
    IdentityModuleDbContext db,
    IScopeContext scope,
    AccessStamps stamps,
    SecurityEventWriter events) : ICommandHandler<ActivateRoleCommand>
{
    public async Task<Result> HandleAsync(ActivateRoleCommand command, CancellationToken ct = default)
    {
        Role? role = await RoleRules.Visible(db, scope.CompanyId).SingleOrDefaultAsync(r => r.Id == command.RoleId, ct);
        if (role is null)
        {
            return IdentityErrors.RoleNotFound;
        }

        if (role.IsActive)
        {
            return Result.Success();
        }

        role.Activate();
        events.Record(SecurityEventType.RoleActivated, scopeType: ScopeType.Company, scopeId: scope.CompanyId,
            details: new { roleId = role.Id });
        await db.SaveChangesAsync(ct);
        await stamps.BumpUsersOfRoleAsync(role.Id, ct);
        return Result.Success();
    }
}
