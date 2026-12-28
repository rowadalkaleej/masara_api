namespace Identity.Contracts.Parents;

/// <summary>Whose access as a guardian is paused. Identity asks at sign-in and the Students module answers, because Identity does not know the
/// students.</summary>
public interface IPausedGuardians
{
    /// <summary>Whether the user sees no child now, but would see one whose suspension is lifted.</summary>
    Task<bool> IsPausedAsync(Guid guardianUserId, CancellationToken ct = default);
}
