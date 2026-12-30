namespace Identity.Contracts.Users;

/// <summary>Whom the caller may be told of as the one who did something with a record of a branch: themselves, those whom <c>GET identity/users/names</c>
/// names to them, and whoever holds an active role of the staff in that branch now. The caller has to be allowed to read the record: this does not check it.</summary>
public interface IVisibleUsers
{
    /// <summary>Those of <paramref name="userIds"/> whom the caller may know. Of the others it does not say whether there is such an account.</summary>
    /// <param name="branchId">The branch that the record is in now.</param>
    /// <param name="guardians">Those of them who are a guardian of a student, from <see cref="Parents.ILinkedGuardians"/>. The caller asks, because Identity
    /// would ask a third module.</param>
    Task<IReadOnlySet<Guid>> AmongAsync(
        Guid branchId, IReadOnlyCollection<Guid> userIds, IReadOnlySet<Guid> guardians, CancellationToken ct = default);
}
