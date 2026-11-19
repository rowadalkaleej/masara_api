using Microsoft.AspNetCore.Http;

namespace Identity.Infrastructure.Endpoints;

/// <summary>
/// The refresh token's cookie: <c>HttpOnly; Secure; SameSite=Strict</c>, sent only to the auth routes
/// (decision D4: web and API on the same site, so no CSRF token is needed on refresh).
/// </summary>
internal static class RefreshCookie
{
    public const string Name = "masara_refresh";
    public const string Path = "/api/v1/identity/auth";

    public static void Write(HttpResponse response, string token, DateTimeOffset expiresAt) =>
        response.Cookies.Append(Name, token, Options(expiresAt));

    public static void Clear(HttpResponse response) =>
        response.Cookies.Delete(Name, Options(null));

    public static string? Read(HttpRequest request) =>
        request.Cookies.TryGetValue(Name, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static CookieOptions Options(DateTimeOffset? expiresAt) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = Path,
        Expires = expiresAt,
        IsEssential = true,
    };
}
