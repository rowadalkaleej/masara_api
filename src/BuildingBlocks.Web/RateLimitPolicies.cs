namespace BuildingBlocks.Web;

/// <summary>
/// Named rate-limit policies, registered once in <c>Api.DI.AddApi</c> and referenced by name from the
/// endpoint that needs one via <c>.RequireRateLimiting(name)</c>. The constants live here, not in
/// <c>Api</c>, because module <c>*.Infrastructure</c> projects map the endpoints and cannot reference
/// <c>Api</c>.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>Sign-in: a strict fixed window keyed by client IP. Account lockout stops guessing one
    /// account; this stops one client trying many.</summary>
    public const string AuthLogin = "auth-login";

    /// <summary>Token refresh/revoke: keyed by client IP with a generous default. Refresh tokens are
    /// random, so this is a flood limit, not a guessing defence.</summary>
    public const string AuthRefresh = "auth-refresh";

    /// <summary>Change-password/logout: keyed by the signed-in user, falling back to client IP.</summary>
    public const string AuthSession = "auth-session";
}
