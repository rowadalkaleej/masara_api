using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Identity.Application.Features.Users;
using Identity.Contracts.Auth;
using Identity.Contracts.Parents;
using Identity.Domain;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Identity.Infrastructure.Auth;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SecurityEvents;
using Identity.Infrastructure.Sessions;
using Identity.Infrastructure.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Auth.Password;

/// <summary>Sets a password from an invitation or reset link (BR-IAM-002 recovery). The token is single use;
/// an unknown, spent or expired one gets the same error. Every earlier session ends.</summary>
internal sealed class ResetPasswordHandler(
    IdentityModuleDbContext db,
    IPasswordHasher<ApplicationUser> hasher,
    PasswordPolicy policy,
    SessionRevoker sessions,
    SecurityEventWriter events,
    IPausedGuardians pausedGuardians,
    TimeProvider clock) : ICommandHandler<ResetPasswordCommand>
{
    public async Task<Result> HandleAsync(ResetPasswordCommand command, CancellationToken ct = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        byte[] hash = RefreshTokens.Hash(command.Token);
        Guid? owner = await db.PasswordResetTokens.Where(t => t.TokenHash == hash).Select(t => (Guid?)t.UserId).SingleOrDefaultAsync(ct);
        if (owner is not { } userId || await UserLock.LockAsync(db, userId, ct) is not { } user)
        {
            return IdentityErrors.InvalidResetToken;
        }

        // After the lock: of two requests with the same link, the second finds it used.
        PasswordResetToken token = await db.PasswordResetTokens.SingleAsync(t => t.TokenHash == hash, ct);
        if (!token.IsUsableAt(now))
        {
            return IdentityErrors.InvalidResetToken;
        }

        if (await PausedAccess.IsAllTheyHaveAsync(db, pausedGuardians, user, ct))
        {
            return IdentityErrors.GuardianAccessPaused;
        }

        if (!user.IsActive)
        {
            return IdentityErrors.InvalidResetToken;
        }

        IReadOnlyList<string> failures = await policy.CheckAsync(user, command.NewPassword, ct);
        if (failures.Count > 0)
        {
            return IdentityErrors.WeakPassword(failures);
        }

        token.MarkUsed(now);
        user.CompletePasswordReset(hasher.HashPassword(user, command.NewPassword));
        await sessions.RevokeAllAsync(user.Id, null, SessionRevokeReason.PasswordChanged, null, ct);
        events.Record(SecurityEventType.PasswordResetCompleted, user.Id, details: new { purpose = token.Purpose.ToString() });
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>The signed-in user's own password change. Clears "must change password"; this session continues,
/// every other one ends.</summary>
internal sealed class ChangePasswordHandler(
    IdentityModuleDbContext db,
    ICurrentUser currentUser,
    IPasswordHasher<ApplicationUser> hasher,
    PasswordPolicy policy,
    SessionRevoker sessions,
    SessionStateCache sessionCache,
    SecurityEventWriter events) : ICommandHandler<ChangePasswordCommand>
{
    public async Task<Result> HandleAsync(ChangePasswordCommand command, CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId || currentUser.SessionId is not { } sessionId)
        {
            return IdentityErrors.SessionExpired;
        }

        // The session may have ended while this waited for the lock: a deactivation or a reset by an administrator.
        ApplicationUser? user = await UserLock.LockAsync(db, userId, ct);
        UserSession? current = await db.Sessions.SingleOrDefaultAsync(s => s.Id == sessionId, ct);
        if (user is null || current is null or { IsRevoked: true })
        {
            return IdentityErrors.SessionExpired;
        }

        if (user.PasswordHash is null
            || hasher.VerifyHashedPassword(user, user.PasswordHash, command.CurrentPassword) == PasswordVerificationResult.Failed)
        {
            return IdentityErrors.WrongCurrentPassword;
        }

        IReadOnlyList<string> failures = await policy.CheckAsync(user, command.NewPassword, ct);
        if (failures.Count > 0)
        {
            return IdentityErrors.WeakPassword(failures);
        }

        user.ChangePassword(hasher.HashPassword(user, command.NewPassword));
        current.AdoptSecurityStamp(user.SecurityStamp!);
        sessionCache.Evict(sessionId);
        await sessions.RevokeAllAsync(userId, userId, SessionRevokeReason.PasswordChanged, sessionId, ct);
        events.Record(SecurityEventType.PasswordChanged, userId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ResetPasswordValidator : FluentValidation.AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordValidator()
    {
        RuleFor(c => c.Token).NotEmpty().MaximumLength(200);
        RuleFor(c => c.NewPassword).NotEmpty().MaximumLength(256);
    }
}

internal sealed class ChangePasswordValidator : FluentValidation.AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordValidator()
    {
        RuleFor(c => c.CurrentPassword).NotEmpty().MaximumLength(256);
        RuleFor(c => c.NewPassword).NotEmpty().MaximumLength(256);
    }
}
