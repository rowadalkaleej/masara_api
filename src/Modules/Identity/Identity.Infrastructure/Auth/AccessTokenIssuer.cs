using System.Security.Claims;
using System.Text;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Identity.Infrastructure.Auth;

/// <summary>
/// Issues the access token: an HS256 JWT with <c>sub</c> (user), <c>sid</c> (session), <c>jti</c>,
/// <c>iat</c>, <c>exp</c> and <c>email</c> (for the audit trail's actor snapshot). No permissions and no
/// branch: those are resolved per request. Signed with <c>JwtSettings:Key</c>, the same key and issuer the
/// host validates with.
/// </summary>
internal sealed class AccessTokenIssuer
{
    private readonly SigningCredentials credentials;
    private readonly string? issuer;
    private readonly string? audience;
    private readonly JsonWebTokenHandler handler = new() { SetDefaultTimesOnTokenCreation = false };

    public AccessTokenIssuer(IConfiguration cfg)
    {
        string key = cfg["JwtSettings:Key"] is { Length: > 0 } configured
            ? configured
            : throw new InvalidOperationException("JwtSettings:Key is not configured.");
        credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        issuer = cfg["JwtSettings:Issuer"];
        audience = cfg["JwtSettings:Audience"];
    }

    public string Issue(ApplicationUser user, UserSession session, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = credentials,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Sid, session.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
                new Claim(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            ]),
        };

        return handler.CreateToken(descriptor);
    }
}
