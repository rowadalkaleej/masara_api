using System.Net;
using Identity.Contracts.Auth;
using Identity.Contracts.Me;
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
            ToMe(user));
    }

    public static MeResponse ToMe(ApplicationUser user) => new(
        user.Id,
        user.FullName,
        user.Email ?? string.Empty,
        user.PhoneNumber,
        user.PreferredLanguage,
        user.ProfileImageKey is not null,
        user.MustChangePassword);

    public static IPAddress? ParseIp(string? ip) => IPAddress.TryParse(ip, out IPAddress? address) ? address : null;
}
