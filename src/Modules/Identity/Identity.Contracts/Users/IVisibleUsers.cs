namespace Identity.Contracts.Users;

/// <summary>Whose account the caller can open: the rule by which <c>GET identity/users/names</c> names them, and the caller's own.</summary>
public interface IVisibleUsers
{
    /// <summary>Those of <paramref name="userIds"/> whose account the caller can open. Of the others it does not say whether there is such an account.</summary>
    Task<IReadOnlySet<Guid>> AmongAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);
}
