using System.Net;
using Identity.Application.Features.Me.Profile;
using Identity.Contracts.Auth;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Identity.Infrastructure.Auth;

namespace Identity.Application.Features.Auth;

/// <summary>Builds the access token and the response shared by sign-in and refresh.</summary>
internal static class SessionIssuer
{
    public static IssuedSession Issue(
        AccessTokenIssuer tokens,
        ApplicationUser user,
        UserSession session,
        string refreshToken,
        SessionPolicy policy,
        DateTimeOffset now)
    {
        DateTimeOffset expiresAt = now + policy.AccessTokenLifetime;
        return new IssuedSession(
            tokens.Issue(user, session, now, expiresAt),
            expiresAt,
            refreshToken,
            session.AbsoluteExpiresAt,
            session.IdleExpiresAt - now,
            session.IdleExpiresAt < session.AbsoluteExpiresAt,
            user.ToMe());
    }

    public static IPAddress? ParseIp(string? ip) => IPAddress.TryParse(ip, out IPAddress? address) ? address : null;
}
