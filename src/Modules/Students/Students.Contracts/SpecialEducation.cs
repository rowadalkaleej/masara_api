namespace Students.Contracts;

/// <summary>
/// Who acts as special education Supervisor on a student. The one place other modules ask (Diagnosis, Iep,
/// Conversations): nobody is assigned to single students, so the answer is worked out on each call from the user's
/// roles and the student's branch now, and nothing is stored that a transfer would have to refresh.
/// </summary>
public interface ISpecialEducationSupervision
{
    /// <summary>Whether the user is an active Head Supervisor, or an active Supervisor in the student's current
    /// branch. False for an unknown student. Says nothing about the higher roles, whose access stays with their
    /// permissions, nor about the status of the branch (<c>IScopeContext</c> does).</summary>
    Task<bool> CanActAsSupervisorAsync(Guid userId, Guid studentId, CancellationToken ct = default);

    /// <summary>Those of <paramref name="studentIds"/> the user may act on as Supervisor, by the same rule, for a list:
    /// the number of students does not change the number of queries.</summary>
    Task<IReadOnlyList<Guid>> WhereCanActAsSupervisorAsync(Guid userId, IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}
