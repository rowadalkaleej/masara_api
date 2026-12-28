namespace Identity.Contracts.Parents;

/// <summary>Who is only a guardian: they hold the Parent role and no other active role. They have nothing but the Guardian portal, so they
/// are kept out altogether while it is closed.</summary>
public interface IOnlyGuardians
{
    Task<IReadOnlySet<Guid>> AmongAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);
}
