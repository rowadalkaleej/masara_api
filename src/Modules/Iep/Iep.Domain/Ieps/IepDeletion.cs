using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>That a Draft IEP was deleted, by whom and why. It is all that stays of the IEP, whose id is its key, so the audit log shows the two
/// together. Administrators read the reason there.</summary>
internal sealed class IepDeletion : IAuditable
{
    private IepDeletion()
    {
    }

    public Guid IepId { get; private set; }
    public Guid StudentId { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public Guid DeletedBy { get; private set; }
    public DateTimeOffset DeletedAt { get; private set; }

    /// <summary>Who had printed it, each once: a copy on paper can still be there, and the log of the prints goes with the IEP.</summary>
    public IReadOnlyList<Guid> PrintedBy { get; private set; } = [];

    public static IepDeletion Of(IndividualPlan iep, string reason, IReadOnlyList<Guid> printedBy, Guid by, DateTimeOffset now) => new()
    {
        IepId = iep.Id,
        StudentId = iep.StudentId,
        Reason = reason,
        DeletedBy = by,
        DeletedAt = now,
        PrintedBy = printedBy,
    };
}
