using SharedKernel;

namespace Students.Domain.Students;

/// <summary>A time in which the guardians are kept out through this student. The reason is for the staff alone. It ends only when it is lifted: it stands also while
/// the student has left, and a student who comes back is <see cref="StudentStatus.Suspended"/> again.</summary>
internal sealed class StudentSuspension : IAuditable
{
    public const int ReasonMaxLength = 500;

    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid StudentId { get; init; }
    public string Reason { get; init; } = string.Empty;
    public DateTimeOffset SuspendedAt { get; init; }
    public Guid? SuspendedBy { get; init; }

    /// <summary>Null while it stands. A student has at most one that does.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    public Guid? EndedBy { get; private set; }

    public void End(Guid? by, DateTimeOffset now)
    {
        EndedAt = now;
        EndedBy = by;
    }
}
