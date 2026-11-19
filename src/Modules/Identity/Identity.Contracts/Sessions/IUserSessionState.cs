namespace Identity.Contracts.Sessions;

/// <summary>
/// The per-request session check the host runs after the access token is validated: the session exists,
/// is neither revoked nor expired, belongs to an active user, and the user's security stamp has not changed
/// since it started. Any "no" is a 401. Answers are cached for a few seconds; every write that ends a
/// session evicts its entry, so a revocation applies on the next request.
/// </summary>
public interface IUserSessionState
{
    Task<bool> IsValidAsync(Guid userId, Guid sessionId, CancellationToken ct = default);
}
