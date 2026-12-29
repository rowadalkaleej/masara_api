using BuildingBlocks;
using BuildingBlocks.Messaging;
using Identity.Application.Features.Users;
using Identity.Contracts;
using Identity.Contracts.Access;
using Identity.Contracts.Parents;
using Identity.Contracts.Users;
using Identity.Domain;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.SecurityEvents;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Permissions;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SecurityEvents;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Identity.Application.Features.Access;

internal sealed class GetMyBranchesHandler(
    IdentityModuleDbContext db, ScopeContext scope, ICurrentUser currentUser, IGuardianBranches guardianBranches)
    : IQueryHandler<GetMyBranchesQuery, IReadOnlyList<MyBranch>>
{
    public async Task<Result<IReadOnlyList<MyBranch>>> HandleAsync(GetMyBranchesQuery query, CancellationToken ct = default)
    {
        Result<(Portal? Portal, IReadOnlyList<Portal> Held)> resolved = await scope.ResolvePortalAsync(query.Portal, ct);
        if (resolved.IsFailure)
        {
            return Result.Failure<IReadOnlyList<MyBranch>>(resolved.Error);
        }

        (Portal? portal, IReadOnlyList<Portal> held) = resolved.Value;
        IReadOnlyList<(BranchSummary Branch, IReadOnlySet<string> Permissions)> branches = await scope.GetWorkableBranchesAsync(portal, ct);
        Guid userId = currentUser.UserId ?? Guid.Empty;
        var roles = await (
            from a in db.Assignments.AsNoTracking()
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where a.UserId == userId && r.IsActive
            select new { a.ScopeType, a.ScopeId, r.Id, r.NameAr, r.NameEn, r.SystemKey })
            .ToListAsync(ct);
        if (portal is not null)
        {
            roles.RemoveAll(r => PortalGrants.PortalOf(r.SystemKey) != portal);
        }

        // The Parent role is given for the whole organization, but a guardian's branches are those of their children.
        if (portal == Portal.Guardian || held is [Portal.Guardian])
        {
            IReadOnlySet<Guid> childBranches = await guardianBranches.GetBranchIdsAsync(userId, ct);
            branches = [.. branches.Where(b => childBranches.Contains(b.Branch.Id))];
        }

        return branches.Select(b => new MyBranch(
                b.Branch.Id, b.Branch.Code, b.Branch.NameAr, b.Branch.NameEn, b.Branch.IsActive,
                [.. roles
                    .Where(r => r.ScopeType != ScopeType.Branch || r.ScopeId == b.Branch.Id)
                    .Select(r => new RoleName(r.Id, r.NameAr, r.NameEn, r.SystemKey))
                    .DistinctBy(r => r.Id)]))
            .ToList();
    }
}

internal sealed class GetMyPermissionsHandler(ScopeContext scope)
    : IQueryHandler<GetMyPermissionsQuery, MyPermissions>
{
    public async Task<Result<MyPermissions>> HandleAsync(GetMyPermissionsQuery query, CancellationToken ct = default)
    {
        Result<(Portal? Portal, IReadOnlyList<Portal> Held)> resolved = await scope.ResolvePortalAsync(query.Portal, ct);
        if (resolved.IsFailure)
        {
            return resolved.Error;
        }

        (Portal? portal, IReadOnlyList<Portal> held) = resolved.Value;
        IReadOnlySet<string> permissions = await scope.GetPermissionsAsync(portal, ct);
        return new MyPermissions(
            scope.ActiveBranchId, [.. permissions.Order(StringComparer.Ordinal)], held.Contains(Portal.Guardian), portal, held);
    }
}

internal sealed class GetMySpecialEducationScopeHandler(IUserDirectory users, IBranchDirectory branches, ICurrentUser currentUser)
    : IQueryHandler<GetMySpecialEducationScopeQuery, MySpecialEducationScope>
{
    public async Task<Result<MySpecialEducationScope>> HandleAsync(GetMySpecialEducationScopeQuery query, CancellationToken ct = default)
    {
        SpecialEducationScope held = await users.GetSpecialEducationScopeAsync(currentUser.UserId ?? Guid.Empty, ct);
        return new MySpecialEducationScope(
            held.IsHeadSupervisor,
            [.. (await branches.GetManyAsync(held.SupervisorBranchIds, ct))
                .OrderBy(b => b.Code, StringComparer.Ordinal)
                .Select(b => new SupervisorBranch(b.Id, b.Code, b.NameAr, b.NameEn, b.IsActive))]);
    }
}

internal sealed class GetUserAccessHandler(IdentityModuleDbContext db, ScopeContext scope, IBranchDirectory branches)
    : IQueryHandler<GetUserAccessQuery, UserAccess>
{
    public async Task<Result<UserAccess>> HandleAsync(GetUserAccessQuery query, CancellationToken ct = default)
    {
        if (!await (await UserVisibility.ForAccessAsync(db, scope, ct)).AnyAsync(u => u.Id == query.UserId, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        List<AssignmentItem> items = await AccessQueries.AssignmentsOf(db, query.UserId).ToListAsync(ct);
        var branchById = (await branches.GetManyAsync(
            items.Where(i => i.Scope == AccessLevel.Branch).Select(i => i.ScopeId!.Value), ct)).ToDictionary(b => b.Id);

        return new UserAccess(
            query.UserId,
            [.. items.Where(i => i.Scope == AccessLevel.Platform)],
            [.. items.Where(i => i.Scope == AccessLevel.Branch && branchById.ContainsKey(i.ScopeId!.Value))
                .GroupBy(i => i.ScopeId!.Value)
                .Select(g => branchById[g.Key])
                .OrderBy(b => b.Code, StringComparer.Ordinal)
                .Select(b => new BranchAccess(b.Id, b.Code, b.NameAr, b.NameEn, b.IsActive,
                    [.. items.Where(i => i.ScopeId == b.Id)]))],
            await SupervisorAppointments.ReadAsync(db, branches, db.SupervisorAppointments.Where(a => a.UserId == query.UserId), ct));
    }
}

internal static class AccessQueries
{
    public static IQueryable<AssignmentItem> AssignmentsOf(IdentityModuleDbContext db, Guid userId) =>
        from a in db.Assignments.AsNoTracking()
        join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
        where a.UserId == userId
        orderby a.AssignedAt
        select new AssignmentItem(
            a.Id, r.Id, r.NameAr, r.NameEn, r.SystemKey, r.IsActive,
            a.ScopeType == ScopeType.Platform ? AccessLevel.Platform : AccessLevel.Branch,
            a.ScopeId, a.AssignedAt);

    /// <summary>BR-014: the caller holds <c>identity.access.assign</c> at the scope and every permission of the role there,
    /// markers aside (a branch manager appoints teachers without being one) and, for the two supervisor roles, their
    /// supervisor-only permissions aside (an administrator appoints supervisors without being one), and for the Organization
    /// Administrator what is for that role alone (a Platform Administrator appoints the first one). The Supervisor role
    /// asks for <c>identity.supervisors.appoint</c> instead, which only platform roles can hold.</summary>
    public static async Task<bool> MayDelegateAsync(
        ScopeContext scope, PermissionCatalog catalog, Role role, ScopeType scopeType, Guid? scopeId, CancellationToken ct)
    {
        string assign = role.IsSpecialEducationSupervisor ? IdentityPermissions.SupervisorsAppoint : IdentityPermissions.AccessAssign;
        IReadOnlySet<string> held = await scope.PermissionsAtAsync(scopeType, scopeType == ScopeType.Branch ? scopeId : null, ct);
        return held.Contains(assign) && role.PermissionCodes.All(c => catalog.MayGive(held, c, role));
    }
}

internal sealed class AssignRoleHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    PermissionCatalog catalog,
    IBranchDirectory branches,
    ICurrentUser currentUser,
    AccessStamps stamps,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<AssignRoleCommand, GivenRole>
{
    public async Task<Result<GivenRole>> HandleAsync(AssignRoleCommand command, CancellationToken ct = default)
    {
        if (!await (await UserVisibility.ForAccessAsync(db, scope, ct)).AnyAsync(u => u.Id == command.UserId, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        Role? role = await Roles.RoleRules.Visible(db).Include(r => r.Permissions)
            .SingleOrDefaultAsync(r => r.Id == command.RoleId, ct);
        if (role is null)
        {
            return IdentityErrors.RoleNotFound;
        }

        if (!role.IsActive)
        {
            return IdentityErrors.RoleInactive;
        }

        if (role.IsSystemManaged)
        {
            return IdentityErrors.RoleSystemManaged;
        }

        (ScopeType scopeType, Guid? scopeId) = role.Level switch
        {
            ScopeType.Platform => (ScopeType.Platform, (Guid?)null),
            _ => (ScopeType.Branch, command.BranchId),
        };

        if (scopeType == ScopeType.Branch)
        {
            if (command.BranchId is not { } branchId)
            {
                return IdentityErrors.BranchRequired;
            }

            if (await branches.GetAsync(branchId, ct) is null)
            {
                return IdentityErrors.DelegationExceedsScope;
            }
        }

        if (!await AccessQueries.MayDelegateAsync(scope, catalog, role, scopeType, scopeId, ct))
        {
            return IdentityErrors.DelegationExceedsScope;
        }

        if (command.UserId == currentUser.UserId && catalog.WouldGiveThemselves(await scope.PermissionsAtAsync(ScopeType.Platform, null, ct), role))
        {
            return IdentityErrors.DelegationExceedsScope;
        }

        if (role.IsSpecialEducationSupervisor)
        {
            // An approval saves the user too: from here on it is either over, or the appointment still waits.
            await UserLock.LockAsync(db, command.UserId, ct);
        }

        if (await db.Assignments.AnyAsync(
                a => a.UserId == command.UserId && a.RoleId == role.Id && a.ScopeType == scopeType && a.ScopeId == scopeId, ct))
        {
            return IdentityErrors.AlreadyAssigned;
        }

        if (role.IsSpecialEducationSupervisor)
        {
            if (await db.SupervisorAppointments.AnyAsync(a => a.UserId == command.UserId && a.BranchId == scopeId, ct))
            {
                return IdentityErrors.AlreadyWaiting;
            }

            SupervisorAppointment appointment = SupervisorAppointments.Ask(
                db, events, command.UserId, scopeId!.Value, currentUser.UserId ?? Guid.Empty, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return new GivenRole(appointment.Id, IsWaiting: true);
        }

        var assignment = UserRoleAssignment.Create(command.UserId, role.Id, scopeType, scopeId, currentUser.UserId, clock.GetUtcNow());
        db.Assignments.Add(assignment);
        events.Record(SecurityEventType.RoleAssigned, command.UserId, scopeType, scopeId, new { roleId = role.Id });
        await db.SaveChangesAsync(ct);
        await stamps.BumpUserAsync(command.UserId, ct);

        return new GivenRole(assignment.Id, IsWaiting: false);
    }
}

internal sealed class UnassignRoleHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    PermissionCatalog catalog,
    AccessStamps stamps,
    SecurityEventWriter events) : ICommandHandler<UnassignRoleCommand>
{
    public async Task<Result> HandleAsync(UnassignRoleCommand command, CancellationToken ct = default)
    {
        UserRoleAssignment? assignment = await db.Assignments
            .SingleOrDefaultAsync(a => a.Id == command.AssignmentId && a.UserId == command.UserId, ct);
        if (assignment is null || !await (await UserVisibility.ForAccessAsync(db, scope, ct)).AnyAsync(u => u.Id == command.UserId, ct))
        {
            return IdentityErrors.AssignmentNotFound;
        }

        Role role = await db.Roles.Include(r => r.Permissions).SingleAsync(r => r.Id == assignment.RoleId, ct);
        if (role.IsSystemManaged)
        {
            return IdentityErrors.RoleSystemManaged;
        }

        if (!await AccessQueries.MayDelegateAsync(scope, catalog, role, assignment.ScopeType, assignment.ScopeId, ct))
        {
            return IdentityErrors.DelegationExceedsScope;
        }

        if (role.IsPlatformAdministrator && !await OtherActivePlatformAdministratorExistsAsync(assignment, ct))
        {
            return IdentityErrors.LastPlatformAdministrator;
        }

        db.Assignments.Remove(assignment);
        events.Record(SecurityEventType.RoleUnassigned, command.UserId, assignment.ScopeType, assignment.ScopeId, new { roleId = role.Id });
        await db.SaveChangesAsync(ct);
        await stamps.BumpUserAsync(command.UserId, ct);
        return Result.Success();
    }

    private Task<bool> OtherActivePlatformAdministratorExistsAsync(UserRoleAssignment removing, CancellationToken ct) =>
        db.Assignments.AnyAsync(
            a => a.Id != removing.Id
                && a.UserId != removing.UserId
                && a.RoleId == removing.RoleId
                && db.Users.Any(u => u.Id == a.UserId && u.IsActive),
            ct);
}
