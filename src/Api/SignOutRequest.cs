namespace Api;

/// <summary>
/// Signing out skips the checks of the session and of the active branch: whatever is wrong with either, the caller must
/// be able to leave, or the refresh cookie would sign them back in. The endpoint does nothing but end sessions.
/// </summary>
internal static class SignOutRequest
{
    public static bool Is(HttpRequest request) =>
        request.Path.Equals("/api/v1/identity/auth/logout", StringComparison.OrdinalIgnoreCase);
}
