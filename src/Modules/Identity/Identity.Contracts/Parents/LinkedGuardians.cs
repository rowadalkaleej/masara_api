namespace Identity.Contracts.Parents;

/// <summary>Who is a guardian, with access or not. Identity asks and the Students module answers, because Identity does not know the
/// students: a guardian without access has no role.</summary>
public interface ILinkedGuardians
{
    /// <summary>Those of the users who are a guardian of any student, whatever the status of the student is.</summary>
    Task<IReadOnlySet<Guid>> AmongAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);
}
