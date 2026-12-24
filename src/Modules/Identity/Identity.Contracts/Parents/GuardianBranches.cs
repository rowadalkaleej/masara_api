namespace Identity.Contracts.Parents;

/// <summary>Where a guardian's children are. Identity asks and the Students module answers, because Identity does not
/// know the students.</summary>
public interface IGuardianBranches
{
    /// <summary>The current branches, active or not, of the children the guardian has access to. Read on every call: a
    /// transfer or a changed guardian link does not change the guardian's access stamp.</summary>
    Task<IReadOnlySet<Guid>> GetBranchIdsAsync(Guid guardianUserId, CancellationToken ct = default);
}
