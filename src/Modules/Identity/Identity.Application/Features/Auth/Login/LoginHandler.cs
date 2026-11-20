using BuildingBlocks.Messaging;
using Configuration.Contracts.Settings;
using Identity.Contracts.Auth;
using Identity.Domain;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Identity.Infrastructure.Auth;
using Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Auth.Login;

/// <summary>
/// Email and password sign-in (BR-IAM-002, AC-003). Every attempt writes a security event. Unknown email
/// and wrong password give the same error and take about the same time (a hash is always verified).
/// The password is checked before the account's state, so "deactivated" is only revealed to someone who
/// knows the password. Reaching the failed-attempt limit locks the account for the configured duration.
/// </summary>
internal sealed class LoginHandler(
    IdentityModuleDbContext db,
    IPasswordHasher<ApplicationUser> hasher,
    ISettingsReader settings,
    AccessTokenIssuer tokens,
    TimeProvider clock) : ICommandHandler<LoginCommand, IssuedSession>
{
    // A valid hash of a random password, verified for unknown emails so they cost the same as known ones.
    private static readonly Lazy<string> DummyHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(null!, Guid.NewGuid().ToString("N")));

    public async Task<Result<IssuedSession>> HandleAsync(LoginCommand command, CancellationToken ct = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        string normalizedEmail = ApplicationUser.NormalizeEmail(command.Email);
        System.Net.IPAddress? ip = SessionIssuer.ParseIp(command.Client.IpAddress);
        SessionPolicy policy = await SessionPolicy.ReadAsync(settings, ct);

        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, ct);
        if (user is null)
        {
            hasher.VerifyHashedPassword(null!, DummyHash.Value, command.Password);
            return await FailAsync(null, normalizedEmail, LoginFailureReasons.UnknownUser, IdentityErrors.InvalidCredentials);
        }

        if (user.IsLockedOutAt(now))
        {
            return await FailAsync(user, null, LoginFailureReasons.LockedOut, IdentityErrors.LockedOut(user.LockoutEnd!.Value - now));
        }

        PasswordVerificationResult verification = user.PasswordHash is null
            ? PasswordVerificationResult.Failed
            : hasher.VerifyHashedPassword(user, user.PasswordHash, command.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            if (user.PasswordHash is null)
            {
                hasher.VerifyHashedPassword(user, DummyHash.Value, command.Password);
            }

            bool lockedNow = user.RegisterFailedSignIn(policy.MaxFailedAttempts, policy.LockoutDuration, now);
            Record(SecurityEventType.LoginFailed, user, null, new { reason = LoginFailureReasons.BadPassword });
            if (!lockedNow)
            {
                await db.SaveChangesAsync(ct);
                return IdentityErrors.InvalidCredentials;
            }

            Record(SecurityEventType.AccountLockedOut, user, null, new { lockedUntil = user.LockoutEnd });
            await db.SaveChangesAsync(ct);
            return IdentityErrors.LockedOut(policy.LockoutDuration);
        }

        if (!user.IsActive)
        {
            return await FailAsync(user, null, LoginFailureReasons.Inactive, IdentityErrors.Inactive);
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.SetPasswordHash(hasher.HashPassword(user, command.Password), user.MustChangePassword);
        }

        user.RegisterSuccessfulSignIn(now);
        (string refreshToken, byte[] refreshHash) = RefreshTokens.Create();
        var session = UserSession.Start(
            user.Id, user.SecurityStamp!, refreshHash, now, policy.IdleTimeout, policy.AbsoluteTimeout,
            ip, command.Client.UserAgent);
        db.Sessions.Add(session);
        Record(SecurityEventType.LoginSucceeded, user, session.Id, details: null);
        await db.SaveChangesAsync(ct);

        return SessionIssuer.Issue(tokens, user, session, refreshToken, policy, now);

        void Record(SecurityEventType type, ApplicationUser? target, Guid? sessionId, object? details) =>
            db.SecurityEvents.Add(SecurityEvent.Record(
                type,
                now,
                // The actor is known only once the password is proven.
                actorUserId: type == SecurityEventType.LoginSucceeded ? target?.Id : null,
                targetUserId: target?.Id,
                targetEmail: target is null ? normalizedEmail : null,
                sessionId: sessionId,
                ipAddress: ip,
                userAgent: command.Client.UserAgent,
                details: details));

        async Task<Result<IssuedSession>> FailAsync(ApplicationUser? target, string? email, string reason, Error error)
        {
            db.SecurityEvents.Add(SecurityEvent.Record(
                SecurityEventType.LoginFailed,
                now,
                targetUserId: target?.Id,
                targetEmail: email,
                ipAddress: ip,
                userAgent: command.Client.UserAgent,
                details: new { reason }));
            await db.SaveChangesAsync(ct);
            return error;
        }
    }
}
