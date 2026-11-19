using System.IdentityModel.Tokens.Jwt;
using BuildingBlocks;

namespace Api;

/// <summary>The only place <see cref="ICurrentUser"/> touches <see cref="HttpContext"/>; modules
/// never see it. Inbound claim mapping is off (see <c>DI.AddApi</c>), so claims keep their JWT names.</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId => ReadGuid(JwtRegisteredClaimNames.Sub);

    public Guid? SessionId => ReadGuid(JwtRegisteredClaimNames.Sid);

    public bool IsAuthenticated => accessor.HttpContext?.User.Identity?.IsAuthenticated ?? false;

    private Guid? ReadGuid(string claimType) =>
        IsAuthenticated && Guid.TryParse(accessor.HttpContext?.User.FindFirst(claimType)?.Value, out Guid value)
            ? value
            : null;
}
