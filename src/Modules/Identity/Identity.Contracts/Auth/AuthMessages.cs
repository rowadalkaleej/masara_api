using System.Text;
using BuildingBlocks.Messaging;
using Identity.Contracts.Me;

namespace Identity.Contracts.Auth;

/// <summary>Where a request came from, recorded on sessions and security events.</summary>
public sealed record ClientInfo(string? IpAddress, string? UserAgent)
{
    public static readonly ClientInfo Unknown = new(null, null);
}

/// <summary>Sign in with email and password (BR-IAM-002). A refused attempt still commits its security
/// event and failed-attempt count.</summary>
public sealed record LoginCommand(string Email, string Password, ClientInfo Client)
    : ICommand<IssuedSession>, ICommitOnFailure
{
    // Keeps the password out of anything that prints the record (logs, test output).
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Email = ").Append(Email).Append(", Password = ***, Client = ").Append(Client);
        return true;
    }
}

/// <summary>Sign in with the phone number and password (students plan F2: parents). The phone is matched in E.164
/// form, so <c>05…</c>, <c>9665…</c> and <c>+9665…</c> all work.</summary>
public sealed record LoginWithPhoneCommand(string Phone, string Password, ClientInfo Client)
    : ICommand<IssuedSession>, ICommitOnFailure
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Phone = ").Append(SharedKernel.People.PhoneNumbers.Mask(Phone)).Append(", Password = ***, Client = ").Append(Client);
        return true;
    }
}

/// <summary>Sends a one-time sign-in code by SMS to a parent's phone (students plan G5). Always succeeds for an
/// unknown phone, so the answer tells nothing about who is registered.</summary>
public sealed record RequestSignInCodeCommand(string Phone) : ICommand
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Phone = ").Append(SharedKernel.People.PhoneNumbers.Mask(Phone));
        return true;
    }
}

/// <summary>Sign in with the phone and the code sent to it (students plan G5); failures count toward lockout.</summary>
public sealed record LoginWithPhoneCodeCommand(string Phone, string Code, ClientInfo Client)
    : ICommand<IssuedSession>, ICommitOnFailure
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Phone = ").Append(SharedKernel.People.PhoneNumbers.Mask(Phone)).Append(", Code = ***, Client = ").Append(Client);
        return true;
    }
}

/// <summary>Exchange the refresh token (from the cookie) for a new access token and a rotated refresh token.
/// A replayed token's revocation is committed even though the refresh fails. <paramref name="IdleFor"/> is how long ago
/// the user last did something; null (not told) keeps the idle limit where it is.</summary>
public sealed record RefreshCommand(string RefreshToken, ClientInfo Client, TimeSpan? IdleFor = null)
    : ICommand<IssuedSession>, ICommitOnFailure
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("RefreshToken = ***, Client = ").Append(Client);
        return true;
    }
}

/// <summary>End the caller's session: that of the access token, if it is still valid, and that of the refresh token
/// (from the cookie), if there is one.</summary>
public sealed record LogoutCommand(string? RefreshToken, ClientInfo Client) : ICommand
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("RefreshToken = ***, Client = ").Append(Client);
        return true;
    }
}

/// <summary>
/// What a successful sign-in or refresh produces. The endpoint puts <see cref="RefreshToken"/> in an
/// HttpOnly cookie (expiring at <see cref="RefreshTokenExpiresAt"/>) and returns the rest as
/// <see cref="AuthResponse"/>; the refresh token never appears in a response body.
/// </summary>
public sealed record IssuedSession(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    TimeSpan SessionEndsIn,
    bool ActivityExtendsSession,
    MeResponse User)
{
    public AuthResponse ToResponse() => new(
        AccessToken, ExpiresAt, User, SessionEndsIn.TotalSeconds, ActivityExtendsSession);

    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("AccessToken = ***, ExpiresAt = ").Append(ExpiresAt)
            .Append(", RefreshToken = ***, User = ").Append(User.Id);
        return true;
    }
}

/// <summary>Body of <c>POST auth/login</c> and <c>POST auth/refresh</c>. The branches the user can switch
/// between are added in B3.</summary>
/// <param name="SessionEndsInSeconds">Until the session ends when the user does nothing. A duration, because the clock of
/// the client may be wrong.</param>
/// <param name="ActivityExtendsSession">False when it ends then whatever the user does (the absolute limit).</param>
public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    MeResponse User,
    double SessionEndsInSeconds,
    bool ActivityExtendsSession);

/// <summary>Set a password from an invitation or reset link (anonymous). Spends the token, confirms the
/// email, ends every session.</summary>
public sealed record ResetPasswordCommand(string Token, string NewPassword, ClientInfo Client) : ICommand
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Token = ***, NewPassword = ***, Client = ").Append(Client);
        return true;
    }
}

/// <summary>The signed-in user changes their password: the current session stays, every other one ends.</summary>
public sealed record ChangePasswordCommand(string CurrentPassword, string NewPassword, ClientInfo Client) : ICommand
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("CurrentPassword = ***, NewPassword = ***, Client = ").Append(Client);
        return true;
    }
}

/// <summary>Ask for a reset link. Always accepted, whether or not the email belongs to an active user, so the
/// response never tells who has an account; the email goes out in the background.</summary>
public sealed record ForgotPasswordCommand(string Email, ClientInfo Client) : ICommand;
