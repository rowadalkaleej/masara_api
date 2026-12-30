using Identity.Contracts;
using Identity.Contracts.Parents;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.Users;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Application.Features.Users;

/// <summary>
/// Which users a caller may see or administer (BR-006, BR-014). A caller holding the permission through a
/// platform role sees everyone; otherwise only users assigned in a branch where the caller holds
/// it. Administering a user needs the permission at every scope the user is assigned in, so a branch manager
/// cannot touch an organization administrator.
/// </summary>
internal static class UserVisibility
{
    public static async Task<IQueryable<ApplicationUser>> VisibleAsync(
        IdentityModuleDbContext db, ScopeContext scope, string permission, CancellationToken ct)
    {
        if (await scope.HoldsOrganizationWideAsync(permission, ct))
        {
            return db.Users;
        }

        Guid[] branches = [.. await scope.GetAccessibleBranchIdsAsync(permission, ct)];
        return db.Users.Where(u => db.Assignments.Any(a =>
            a.UserId == u.Id && a.ScopeType == ScopeType.Branch && branches.Contains(a.ScopeId!.Value)));
    }

    /// <summary>The users in the list and on the access screen. Besides those the caller may view, whoever appoints
    /// supervisors finds the staff: everyone but the users who are only parents, with the Parent role or without any. Their profiles stay
    /// closed. The account of who waits to be a Supervisor is one of the staff.</summary>
    public static async Task<IQueryable<ApplicationUser>> ForAccessAsync(
        IdentityModuleDbContext db, ScopeContext scope, ILinkedGuardians guardians, CancellationToken ct)
    {
        IQueryable<ApplicationUser> visible = await VisibleAsync(db, scope, IdentityPermissions.UsersView, ct);
        if (await scope.HoldsOrganizationWideAsync(IdentityPermissions.UsersView, ct)
            || !await scope.HoldsOrganizationWideAsync(IdentityPermissions.SupervisorsAppoint, ct))
        {
            return visible;
        }

        IQueryable<ApplicationUser> withoutRole = StaffWithoutRole(db);
        IQueryable<UserRoleAssignment> staffRoles = StaffRoles(db);
        // An account that was made for the staff can be of a guardian as well.
        var others = await withoutRole.Where(u => !db.SupervisorAppointments.Any(a => a.UserId == u.Id))
            .Select(u => new { u.Id, BySystem = !u.IsActive && u.DeactivatedBy == ApplicationUser.SystemActor }).ToListAsync(ct);
        // The system deactivates only the account of a guardian who has no child with access any more.
        HashSet<Guid> parents = [.. await guardians.AmongAsync(others.Select(u => u.Id), ct), .. others.Where(u => u.BySystem).Select(u => u.Id)];
        return db.Users.Where(u => visible.Any(v => v.Id == u.Id)
            || withoutRole.Any(w => w.Id == u.Id) && !parents.Contains(u.Id)
            || staffRoles.Any(a => a.UserId == u.Id));
    }

    /// <summary>Whom the caller may be told of as the one who did something with a record of this branch: those of <see cref="ForAccessAsync"/>, and whoever
    /// holds an active role of the staff in the branch now. Other modules ask it, so it asks none itself: they say who is a guardian.</summary>
    public static async Task<IQueryable<ApplicationUser>> ForRecordAsync(
        IdentityModuleDbContext db, ScopeContext scope, Guid branchId, IReadOnlySet<Guid> guardians, CancellationToken ct)
    {
        IQueryable<ApplicationUser> visible = await VisibleAsync(db, scope, IdentityPermissions.UsersView, ct);
        if (await scope.HoldsOrganizationWideAsync(IdentityPermissions.UsersView, ct))
        {
            return visible;
        }

        IQueryable<UserRoleAssignment> staffRoles = StaffRoles(db);
        if (!await scope.HoldsOrganizationWideAsync(IdentityPermissions.SupervisorsAppoint, ct))
        {
            return db.Users.Where(u => visible.Any(v => v.Id == u.Id)
                || staffRoles.Any(a => a.UserId == u.Id && a.ScopeType == ScopeType.Branch && a.ScopeId == branchId
                    && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive)));
        }

        IQueryable<ApplicationUser> withoutRole = StaffWithoutRole(db).Where(u =>
            !guardians.Contains(u.Id) && (u.IsActive || u.DeactivatedBy != ApplicationUser.SystemActor)
            || db.SupervisorAppointments.Any(a => a.UserId == u.Id));
        return db.Users.Where(u => visible.Any(v => v.Id == u.Id) || withoutRole.Any(w => w.Id == u.Id) || staffRoles.Any(a => a.UserId == u.Id));
    }

    private static IQueryable<UserRoleAssignment> StaffRoles(IdentityModuleDbContext db) =>
        db.Assignments.Where(a => !db.Roles.Any(r => r.Id == a.RoleId && r.SystemKey == SystemRoleKeys.Parent));

    /// <summary>Accounts without a role that were made for the staff, or that wait to be a Supervisor.</summary>
    private static IQueryable<ApplicationUser> StaffWithoutRole(IdentityModuleDbContext db) =>
        db.Users.Where(u => !db.Assignments.Any(a => a.UserId == u.Id)
            && (!u.MadeForGuardian || db.SupervisorAppointments.Any(a => a.UserId == u.Id)));

    public static async Task<bool> IsVisibleAsync(
        IdentityModuleDbContext db, ScopeContext scope, Guid userId, string permission, CancellationToken ct) =>
        await (await VisibleAsync(db, scope, permission, ct)).AnyAsync(u => u.Id == userId, ct);

    public static async Task<bool> CanManageAsync(
        IdentityModuleDbContext db, ScopeContext scope, Guid userId, string permission, CancellationToken ct)
    {
        var assignments = await db.Assignments.AsNoTracking()
            .Where(a => a.UserId == userId)
            .Select(a => new { a.ScopeType, a.ScopeId })
            .Distinct()
            .ToListAsync(ct);

        if (assignments.Count == 0)
        {
            return await scope.HoldsOrganizationWideAsync(permission, ct);
        }

        foreach (var assignment in assignments)
        {
            IReadOnlySet<string> held = await scope.PermissionsAtAsync(assignment.ScopeType, assignment.ScopeId, ct);
            if (!held.Contains(permission))
            {
                return false;
            }
        }

        return true;
    }
}
