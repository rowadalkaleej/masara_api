using SharedKernel;

namespace Identity.Domain;

/// <summary>Identity's stable error codes; the web app translates each one.</summary>
internal static class IdentityErrors
{
    /// <summary>Unknown email or wrong password: deliberately the same error for both.</summary>
    public static readonly Error InvalidCredentials =
        Error.Unauthorized("auth.invalid_credentials", "The email or password is incorrect.");

    public static Error LockedOut(TimeSpan remaining) =>
        Error.Unauthorized("auth.locked_out", "The account is locked after too many failed sign-in attempts.")
            .WithExtension("retryAfterSeconds", (int)Math.Max(1, Math.Ceiling(remaining.TotalSeconds)));

    public static readonly Error Inactive =
        Error.Unauthorized("auth.inactive", "The account is deactivated.");

    /// <summary>Missing, unknown, revoked or expired refresh token.</summary>
    public static readonly Error SessionExpired =
        Error.Unauthorized("auth.session_expired", "The session has ended. Sign in again.");

    /// <summary>A refresh token that was already rotated: the whole sign-in is revoked.</summary>
    public static readonly Error RefreshReused =
        Error.Unauthorized("auth.refresh_reused", "The session has ended. Sign in again.");

    public static readonly Error UserNotFound =
        Error.NotFound("identity.users.not_found", "The user was not found.");
}
