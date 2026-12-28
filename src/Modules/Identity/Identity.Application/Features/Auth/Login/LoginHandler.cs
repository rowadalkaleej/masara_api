using BuildingBlocks.Messaging;
using Configuration.Contracts.Settings;
using Identity.Application.Features.Users;
using Identity.Contracts.Auth;
using Identity.Domain;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Auth;
using Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Auth.Login;

/// <summary>
/// Email and password sign-in (BR-IAM-002, AC-003). Every attempt writes a security event, but one that only the closed Guardian
/// portal refuses: it is no attack, and guardians try again. Unknown email
/// and wrong password give the same error and take about the same time (a hash is always verified).
/// The password is checked before the account's state, so "deactivated" is only revealed to someone who
/// knows the password. Reaching the failed-attempt limit locks the account for the configured duration.
/// Parents sign in the same way with their phone number (students plan F2), in any written form.
/// </summary>
internal sealed class LoginHandler(
    IdentityModuleDbContext db,
    IPasswordHasher<ApplicationUser> hasher,
    Identity.Infrastructure.Auth.OrganizationSettings settings,
    AccessTokenIssuer tokens,
    BuildingBlocks.OneTimeCodes.IOneTimeCodeService codes,
    Identity.Contracts.Parents.IPausedGuardians pausedGuardians,
    IGuardianPortal guardianPortal,
    ClosedGuardianPortal closedPortal,
    TimeProvider clock) : ICommandHandler<LoginCommand, IssuedSession>, ICommandHandler<LoginWithPhoneCommand, IssuedSession>,
    ICommandHandler<LoginWithPhoneCodeCommand, IssuedSession>, ICommandHandler<RequestSignInCodeCommand>
{
    // A valid hash of a random password, verified for unknown emails so they cost the same as known ones.
    private static readonly Lazy<string> DummyHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(null!, Guid.NewGuid().ToString("N")));

    public async Task<Result<IssuedSession>> HandleAsync(LoginCommand command, CancellationToken ct = default)
    {
        string normalizedEmail = ApplicationUser.NormalizeEmail(command.Email);
        ApplicationUser? user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, ct);
        return await SignInAsync(new SignInAs(user, normalizedEmail), command.Password, null, command.Client, ct);
    }

    public async Task<Result<IssuedSession>> HandleAsync(LoginWithPhoneCommand command, CancellationToken ct = default) =>
        await SignInAsync(await ParentByPhoneAsync(command.Phone, ct), command.Password, null, command.Client, ct);

    public async Task<Result<IssuedSession>> HandleAsync(LoginWithPhoneCodeCommand command, CancellationToken ct = default) =>
        await SignInAsync(await ParentByPhoneAsync(command.Phone, ct), null, command.Code, command.Client, ct);

    public async Task<Result> HandleAsync(RequestSignInCodeCommand command, CancellationToken ct = default)
    {
        // Before the number is looked up: the answer never says who is registered.
        if (await guardianPortal.IsClosedAsync(ct))
        {
            return IdentityErrors.GuardianPortalClosed;
        }

        ApplicationUser? user = (await ParentByPhoneAsync(command.Phone, ct)).User;
        // A guardian whose access is paused gets a code too: only once they prove who they are does the sign-in tell them so.
        if (user is { NormalizedPhone: { } phone } && PausedAccess.CanBePaused(user))
        {
            // A rate-limited request is answered like any other: the answer never says who is registered.
            _ = await codes.SendAsync(phone, BuildingBlocks.OneTimeCodes.OneTimeCodePurpose.SignIn, ct);
        }

        return Result.Success();
    }

    /// <param name="User">As read without a lock; null when nobody is found.</param>
    /// <param name="Identifier">Recorded for an unknown user.</param>
    /// <param name="IsPausedByPhone">By phone: whether they were found only as a guardian whose access is paused. Null by email, where it is asked once the password is
    /// proven.</param>
    private sealed record SignInAs(ApplicationUser? User, string Identifier, bool? IsPausedByPhone = null);

    /// <summary>Phone sign-in is for parents only for now (G6: staff sign in with their email), also for those whose access is paused.</summary>
    private async Task<SignInAs> ParentByPhoneAsync(string raw, CancellationToken ct)
    {
        string? phone = SharedKernel.People.PhoneNumbers.Normalize(raw);
        ApplicationUser? user = phone is null ? null : await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.NormalizedPhone == phone, ct);
        bool isPaused = false;
        if (user is not null && !await ParentAccounts.IsParentAsync(db, user.Id, ct))
        {
            isPaused = await pausedGuardians.IsPausedAsync(user.Id, ct);
            user = isPaused ? user : null;
        }

        return new SignInAs(user, "phone:" + SharedKernel.People.PhoneNumbers.Mask(phone ?? raw), isPaused);
    }

    /// <summary>A user without a password costs the same as a wrong password.</summary>
    private PasswordVerificationResult CheckPassword(ApplicationUser user, string? password)
    {
        if (user.PasswordHash is not null)
        {
            return hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? string.Empty);
        }

        hasher.VerifyHashedPassword(user, DummyHash.Value, password ?? string.Empty);
        return PasswordVerificationResult.Failed;
    }

    /// <summary>The shared sign-in with a password, or (<paramref name="code"/>) a one-time SMS code.</summary>
    private async Task<Result<IssuedSession>> SignInAsync(SignInAs who, string? password, string? code, ClientInfo client, CancellationToken ct)
    {
        (ApplicationUser? found, string identifier, bool? isPausedByPhone) = who;
        DateTimeOffset now = clock.GetUtcNow();
        System.Net.IPAddress? ip = SessionIssuer.ParseIp(client.IpAddress);
        SessionPolicy policy = await SessionPolicy.ReadAsync(settings, ct);

        if (found is null)
        {
            hasher.VerifyHashedPassword(null!, DummyHash.Value, password ?? string.Empty);
            return await FailAsync(null, identifier, LoginFailureReasons.UnknownUser, IdentityErrors.InvalidCredentials);
        }

        if (found.IsLockedOutAt(now))
        {
            return await FailAsync(found, null, LoginFailureReasons.LockedOut, IdentityErrors.LockedOut(found.LockoutEnd!.Value - now));
        }

        // Before the lock, because it is slow on purpose: sign-ins to one account would wait for each other's check.
        PasswordVerificationResult verification = code is null ? CheckPassword(found, password) : PasswordVerificationResult.Failed;

        // From here to the commit, sign-ins to one account run one after the other, each on what the last one saved. So none
        // is refused for a stale version, every wrong attempt is counted, and once the limit is reached those still waiting
        // are locked out, whatever their password.
        ApplicationUser user = (await Features.Users.UserLock.LockAsync(db, found.Id, ct))!;
        if (user.IsLockedOutAt(now))
        {
            return await FailAsync(user, null, LoginFailureReasons.LockedOut, IdentityErrors.LockedOut(user.LockoutEnd!.Value - now));
        }

        if (code is not null)
        {
            verification = user.NormalizedPhone is { } phone && await codes.VerifyAsync(phone, BuildingBlocks.OneTimeCodes.OneTimeCodePurpose.SignIn, code, ct)
                ? PasswordVerificationResult.Success
                : PasswordVerificationResult.Failed;
        }
        else if (user.PasswordHash != found.PasswordHash)
        {
            // Changed since it was checked: the old password must not sign in any more.
            verification = CheckPassword(user, password);
        }

        if (verification == PasswordVerificationResult.Failed)
        {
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

        if (isPausedByPhone is { } isPaused ? isPaused && PausedAccess.CanBePaused(user) : await PausedAccess.IsAllTheyHaveAsync(db, pausedGuardians, user, ct))
        {
            return await FailAsync(user, null, LoginFailureReasons.GuardianAccessPaused, IdentityErrors.GuardianAccessPaused);
        }

        if (!user.IsActive)
        {
            return await FailAsync(user, null, LoginFailureReasons.Inactive, IdentityErrors.Inactive);
        }

        if (await closedPortal.RefusesAsync(user.Id, withPhone: isPausedByPhone is not null, ct))
        {
            return IdentityErrors.GuardianPortalClosed;
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded && password is not null)
        {
            user.SetPasswordHash(hasher.HashPassword(user, password), user.MustChangePassword);
        }

        user.RegisterSuccessfulSignIn(now);
        (string refreshToken, byte[] refreshHash) = RefreshTokens.Create();
        var session = UserSession.Start(
            user.Id, user.SecurityStamp!, refreshHash, now, policy.IdleTimeout, policy.AbsoluteTimeout,
            ip, client.UserAgent);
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
                targetEmail: target is null ? identifier : null,
                sessionId: sessionId,
                ipAddress: ip,
                userAgent: client.UserAgent,
                details: details));

        async Task<Result<IssuedSession>> FailAsync(ApplicationUser? target, string? email, string reason, Error error)
        {
            db.SecurityEvents.Add(SecurityEvent.Record(
                SecurityEventType.LoginFailed,
                now,
                targetUserId: target?.Id,
                targetEmail: email,
                ipAddress: ip,
                userAgent: client.UserAgent,
                details: new { reason }));
            await db.SaveChangesAsync(ct);
            return error;
        }
    }
}
