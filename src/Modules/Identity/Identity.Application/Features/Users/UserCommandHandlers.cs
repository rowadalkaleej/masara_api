using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Identity.Application.Features.Access;
using Identity.Application.Features.Roles;
using Identity.Contracts;
using Identity.Contracts.Users;
using Identity.Domain;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Permissions;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SecurityEvents;
using Identity.Infrastructure.Sessions;
using Identity.Infrastructure.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Identity.Application.Features.Users;

/// <summary>
/// Creates a user (BR-IAM-001, BR-IAM-006) with optional initial roles, each checked like a single assignment
/// (BR-014). A caller who cannot create users organization-wide must give at least one role in their own scope, or
/// the new user would be invisible to them. The Supervisor role waits for a Branch Manager of the branch. Invitation
/// link by email, or a temporary password returned once (decision D3).
/// </summary>
internal sealed class CreateUserHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    PermissionCatalog catalog,
    IBranchDirectory branches,
    ICurrentUser currentUser,
    IPasswordHasher<ApplicationUser> hasher,
    PasswordLinks links,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<CreateUserCommand, CreatedUser>
{
    public async Task<Result<CreatedUser>> HandleAsync(CreateUserCommand command, CancellationToken ct = default)
    {
        string normalized = ApplicationUser.NormalizeEmail(command.Email);
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, ct))
        {
            return IdentityErrors.EmailTaken;
        }

        if (ApplicationUser.NormalizeEmployeeCode(command.Profile?.EmployeeCode) is { } code
            && await db.Users.AnyAsync(u => u.EmployeeCode == code, ct))
        {
            return IdentityErrors.EmployeeCodeTaken;
        }

        if (await UserUniqueness.CheckAsync(db, null, command.PhoneNumber, command.Profile?.NationalId, ct) is { } taken)
        {
            return taken;
        }

        if (command.Assignments.Count == 0 && !await scope.HoldsOrganizationWideAsync(IdentityPermissions.UsersCreate, ct))
        {
            return IdentityErrors.AssignmentRequired;
        }

        DateTimeOffset now = clock.GetUtcNow();
        var user = ApplicationUser.Create(command.Email, command.FullName, currentUser.UserId, now);
        user.UpdateProfile(command.FullName, command.PhoneNumber, command.PreferredLanguage);
        if (command.Profile is not null)
        {
            user.ApplyProfile(command.Profile);
        }

        List<(Role Role, Guid? BranchId)> roles = [];
        foreach (InitialAssignment initial in command.Assignments.DistinctBy(a => (a.RoleId, a.BranchId)))
        {
            Result<(Role Role, Guid? BranchId)> role = await CheckAsync(initial, ct);
            if (role.IsFailure)
            {
                return role.Error;
            }

            roles.Add(role.Value);
        }

        string? temporaryPassword = null;
        if (!command.SendInvitation)
        {
            temporaryPassword = PasswordPolicy.GenerateTemporary();
            user.SetTemporaryPassword(hasher.HashPassword(user, temporaryPassword));
        }

        db.Users.Add(user);
        events.Record(SecurityEventType.UserCreated, user.Id, details: new { invited = command.SendInvitation });
        foreach ((Role role, Guid? branchId) in roles)
        {
            if (role.IsSpecialEducationSupervisor)
            {
                SupervisorAppointments.Ask(db, events, user.Id, branchId!.Value, currentUser.UserId ?? Guid.Empty, now);
                continue;
            }

            db.Assignments.Add(UserRoleAssignment.Create(user.Id, role.Id, role.Level, branchId, currentUser.UserId, now));
            events.Record(SecurityEventType.RoleAssigned, user.Id, role.Level, branchId, new { roleId = role.Id });
        }

        await db.SaveChangesAsync(ct);
        if (command.SendInvitation)
        {
            await links.IssueAsync(user, PasswordTokenPurpose.Invite, currentUser.UserId, ct);
            await db.SaveChangesAsync(ct);
        }

        return new CreatedUser(user.ToDetails(now), temporaryPassword);
    }

    /// <summary>The role, when the caller may give it, with its branch or null for one of the whole organization.</summary>
    private async Task<Result<(Role Role, Guid? BranchId)>> CheckAsync(InitialAssignment initial, CancellationToken ct)
    {
        Role? role = await RoleRules.Visible(db).Include(r => r.Permissions)
            .SingleOrDefaultAsync(r => r.Id == initial.RoleId, ct);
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
            _ => (ScopeType.Branch, initial.BranchId),
        };

        if (scopeType == ScopeType.Branch)
        {
            if (initial.BranchId is not { } branchId)
            {
                return IdentityErrors.BranchRequired;
            }

            if (await branches.GetAsync(branchId, ct) is null)
            {
                return IdentityErrors.DelegationExceedsScope;
            }
        }

        bool mayCreateThere = (await scope.PermissionsAtAsync(scopeType, scopeId, ct)).Contains(IdentityPermissions.UsersCreate);
        if (!mayCreateThere || !await AccessQueries.MayDelegateAsync(scope, catalog, role, scopeType, scopeId, ct))
        {
            return IdentityErrors.DelegationExceedsScope;
        }

        return (role, scopeId);
    }
}

internal sealed class UpdateUserHandler(IdentityModuleDbContext db, ScopeContext scope, TimeProvider clock)
    : ICommandHandler<UpdateUserCommand, UserDetails>
{
    public async Task<Result<UserDetails>> HandleAsync(UpdateUserCommand command, CancellationToken ct = default)
    {
        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.Id == command.UserId, ct);
        if (user is null || !await UserVisibility.CanManageAsync(db, scope, user.Id, IdentityPermissions.UsersUpdate, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        if (command.ExpectedVersion is { } expected && expected != user.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        string normalized = ApplicationUser.NormalizeEmail(command.Email);
        if (normalized != user.NormalizedEmail && await db.Users.AnyAsync(u => u.NormalizedEmail == normalized && u.Id != user.Id, ct))
        {
            return IdentityErrors.EmailTaken;
        }

        if (await UserUniqueness.CheckAsync(db, user.Id, command.PhoneNumber, command.Profile?.NationalId, ct) is { } taken)
        {
            return taken;
        }

        if (command.Profile is not null)
        {
            if (ApplicationUser.NormalizeEmployeeCode(command.Profile.EmployeeCode) is { } code
                && await db.Users.AnyAsync(u => u.EmployeeCode == code && u.Id != user.Id, ct))
            {
                return IdentityErrors.EmployeeCodeTaken;
            }

            user.ApplyProfile(command.Profile);
        }

        user.UpdateProfile(command.FullName, command.PhoneNumber, command.PreferredLanguage);
        user.ChangeEmail(command.Email);
        await db.SaveChangesAsync(ct);
        return user.ToDetails(clock.GetUtcNow());
    }
}

/// <summary>BR-007, AC-008: a deactivated user cannot sign in and every live session ends at once; the account
/// and its history stay. The last active platform administrator and the caller themselves are protected.</summary>
internal sealed class DeactivateUserHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    ICurrentUser currentUser,
    SessionRevoker sessions,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<DeactivateUserCommand>
{
    public async Task<Result> HandleAsync(DeactivateUserCommand command, CancellationToken ct = default)
    {
        ApplicationUser? user = await UserLock.LockAsync(db, command.UserId, ct);
        if (user is null || !await UserVisibility.CanManageAsync(db, scope, user.Id, IdentityPermissions.UsersActivate, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        if (user.Id == currentUser.UserId)
        {
            return IdentityErrors.CannotDeactivateSelf;
        }

        if (!user.IsActive)
        {
            return Result.Success();
        }

        if (await IsLastPlatformAdministratorAsync(user.Id, ct))
        {
            return IdentityErrors.LastPlatformAdministrator;
        }

        DateTimeOffset now = clock.GetUtcNow();
        user.Deactivate(currentUser.UserId ?? Guid.Empty, now);
        await sessions.RevokeAllAsync(user.Id, currentUser.UserId, SessionRevokeReason.UserDeactivated, null, ct);
        events.Record(SecurityEventType.UserDeactivated, user.Id);
        db.Outbox().Enqueue(new UserDeactivated(Guid.CreateVersion7(), now, user.Id));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<bool> IsLastPlatformAdministratorAsync(Guid userId, CancellationToken ct)
    {
        Guid? platformRole = await db.Roles.Where(r => r.SystemKey == SystemRoleKeys.PlatformAdministrator).Select(r => (Guid?)r.Id).SingleOrDefaultAsync(ct);
        return platformRole is { } roleId
            && await db.Assignments.AnyAsync(a => a.UserId == userId && a.RoleId == roleId, ct)
            && !await db.Assignments.AnyAsync(a => a.RoleId == roleId && a.UserId != userId && db.Users.Any(u => u.Id == a.UserId && u.IsActive), ct);
    }
}

internal sealed class ActivateUserHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<ActivateUserCommand>
{
    public async Task<Result> HandleAsync(ActivateUserCommand command, CancellationToken ct = default)
    {
        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.Id == command.UserId, ct);
        if (user is null || !await UserVisibility.CanManageAsync(db, scope, user.Id, IdentityPermissions.UsersActivate, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        if (user.IsActive)
        {
            return Result.Success();
        }

        user.Activate();
        events.Record(SecurityEventType.UserActivated, user.Id);
        db.Outbox().Enqueue(new UserActivated(Guid.CreateVersion7(), clock.GetUtcNow(), user.Id));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ResendInvitationHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    ICurrentUser currentUser,
    PasswordLinks links) : ICommandHandler<ResendInvitationCommand>
{
    public async Task<Result> HandleAsync(ResendInvitationCommand command, CancellationToken ct = default)
    {
        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.Id == command.UserId, ct);
        if (user is null || !await UserVisibility.CanManageAsync(db, scope, user.Id, IdentityPermissions.UsersUpdate, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        if (user.PasswordHash is not null)
        {
            return Error.Conflict("identity.users.invitation_accepted", "The user has already set a password.");
        }

        await links.IssueAsync(user, PasswordTokenPurpose.Invite, currentUser.UserId, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class RevokeUserSessionHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    ICurrentUser currentUser,
    SessionRevoker sessions) : ICommandHandler<RevokeUserSessionCommand>
{
    public async Task<Result> HandleAsync(RevokeUserSessionCommand command, CancellationToken ct = default)
    {
        if (!await UserVisibility.CanManageAsync(db, scope, command.UserId, IdentityPermissions.SessionsManage, ct)
            || !await sessions.RevokeOneAsync(command.UserId, command.SessionId, currentUser.UserId, SessionRevokeReason.ByAdmin, ct))
        {
            return IdentityErrors.SessionNotFound;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Ends every session of the user and rotates their security stamp, so any token still in flight is
/// refused on its next request.</summary>
internal sealed class RevokeUserAccessHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    ICurrentUser currentUser,
    SessionRevoker sessions,
    SecurityEventWriter events) : ICommandHandler<RevokeUserAccessCommand>
{
    public async Task<Result> HandleAsync(RevokeUserAccessCommand command, CancellationToken ct = default)
    {
        // Locked, so that a sign-in on its way is over and its session is among those that end.
        ApplicationUser? user = await UserLock.LockAsync(db, command.UserId, ct);
        if (user is null || !await UserVisibility.CanManageAsync(db, scope, user.Id, IdentityPermissions.SessionsManage, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        user.RotateSecurityStamp();
        int revoked = await sessions.RevokeAllAsync(user.Id, currentUser.UserId, SessionRevokeReason.ByAdmin, null, ct);
        events.Record(SecurityEventType.AccessRevokedByAdmin, user.Id, details: new { sessions = revoked });
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>An administrator resets a user's password: every session ends at once. With a link the current
/// password keeps working until the user sets a new one; without, a temporary password replaces it and must
/// be changed at the next sign-in.</summary>
internal sealed class ResetUserPasswordHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    ICurrentUser currentUser,
    IPasswordHasher<ApplicationUser> hasher,
    PasswordLinks links,
    SessionRevoker sessions,
    SecurityEventWriter events) : ICommandHandler<ResetUserPasswordCommand, AdminPasswordReset>
{
    public async Task<Result<AdminPasswordReset>> HandleAsync(ResetUserPasswordCommand command, CancellationToken ct = default)
    {
        ApplicationUser? user = await UserLock.LockAsync(db, command.UserId, ct);
        if (user is null || !await UserVisibility.CanManageAsync(db, scope, user.Id, IdentityPermissions.UsersResetPassword, ct))
        {
            return IdentityErrors.UserNotFound;
        }

        if (!user.IsActive)
        {
            return IdentityErrors.UserInactive;
        }

        string? temporaryPassword = null;
        if (command.SendLink)
        {
            await links.IssueAsync(user, PasswordTokenPurpose.Reset, currentUser.UserId, ct);
            user.RotateSecurityStamp();
        }
        else
        {
            temporaryPassword = PasswordPolicy.GenerateTemporary();
            user.SetTemporaryPassword(hasher.HashPassword(user, temporaryPassword));
        }

        await sessions.RevokeAllAsync(user.Id, currentUser.UserId, SessionRevokeReason.ByAdmin, null, ct);
        events.Record(SecurityEventType.PasswordResetByAdmin, user.Id, details: new { link = command.SendLink });
        await db.SaveChangesAsync(ct);
        return new AdminPasswordReset(temporaryPassword);
    }
}

/// <summary>The phone (in E.164) and the ID number are unique across users when set (students plan F2, S12).</summary>
internal static class UserUniqueness
{
    public static async Task<Error?> CheckAsync(IdentityModuleDbContext db, Guid? userId, string? phone, string? nationalId, CancellationToken ct)
    {
        if (SharedKernel.People.PhoneNumbers.Normalize(phone) is { } normalized
            && await db.Users.AnyAsync(u => u.NormalizedPhone == normalized && u.Id != userId, ct))
        {
            return IdentityErrors.PhoneTaken;
        }

        string? id = string.IsNullOrWhiteSpace(nationalId) ? null : nationalId.Trim();
        return id is not null && await db.Users.AnyAsync(u => u.NationalId == id && u.Id != userId, ct)
            ? IdentityErrors.NationalIdTaken
            : null;
    }
}
