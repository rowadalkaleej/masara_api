using Students.Contracts;

namespace Integration.Tests.Conversations;

/// <summary>What happens when somebody asks: nothing, or whatever the test puts here (it fails, or waits).</summary>
internal sealed class StudentsTrouble
{
    /// <summary>For the children of a user.</summary>
    public Func<Guid, Task> WhenAskedAbout { get; set; } = _ => Task.CompletedTask;

    /// <summary>For the guardians of a student, as whom to tell of a change.</summary>
    public Func<Guid, Task> WhenAskedWhoSees { get; set; } = _ => Task.CompletedTask;
}

/// <summary>The real students, with the trouble a test makes.</summary>
internal sealed class UnreliableStudents(IStudentDirectory real, StudentsTrouble trouble) : IStudentDirectory
{
    public async Task<IReadOnlySet<Guid>> GetChildrenAsync(Guid guardianUserId, CancellationToken ct = default)
    {
        await trouble.WhenAskedAbout(guardianUserId);
        return await real.GetChildrenAsync(guardianUserId, ct);
    }

    public async Task<IReadOnlySet<Guid>> GetStudentsWithAccessAsync(Guid guardianUserId, CancellationToken ct = default)
    {
        await trouble.WhenAskedAbout(guardianUserId);
        return await real.GetStudentsWithAccessAsync(guardianUserId, ct);
    }

    public Task<IReadOnlySet<Guid>> GetSuspendedChildrenAsync(Guid guardianUserId, CancellationToken ct = default) =>
        real.GetSuspendedChildrenAsync(guardianUserId, ct);

    public async Task<IReadOnlySet<Guid>> GetGuardiansAmongAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds];
        foreach (Guid userId in ids)
        {
            await trouble.WhenAskedAbout(userId);
        }

        return await real.GetGuardiansAmongAsync(ids, ct);
    }

    public Task<IReadOnlyList<StudentSummary>> GetAsync(IEnumerable<Guid> studentIds, CancellationToken ct = default) => real.GetAsync(studentIds, ct);

    public async Task<IReadOnlyList<Guid>> GetGuardianUsersAsync(Guid studentId, CancellationToken ct = default)
    {
        await trouble.WhenAskedWhoSees(studentId);
        return await real.GetGuardianUsersAsync(studentId, ct);
    }

    public async Task<IReadOnlyList<Guid>> GetGuardiansSeeingAsync(Guid studentId, CancellationToken ct = default)
    {
        await trouble.WhenAskedWhoSees(studentId);
        return await real.GetGuardiansSeeingAsync(studentId, ct);
    }

    public Task<IReadOnlySet<Guid>> GetIdsInBranchAsync(Guid branchId, CancellationToken ct = default) => real.GetIdsInBranchAsync(branchId, ct);

    public Task<IReadOnlyList<StudentSummary>> GetApplicantsAndEnrolledAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default) =>
        real.GetApplicantsAndEnrolledAsync(branchIds, ct);

    public Task<IReadOnlyList<StudentGroup>> GetGroupsAsync(IEnumerable<Guid> studentIds, CancellationToken ct = default) =>
        real.GetGroupsAsync(studentIds, ct);

    public Task<EnrolmentSummary?> GetEnrolmentAsync(Guid enrolmentId, CancellationToken ct = default) => real.GetEnrolmentAsync(enrolmentId, ct);
}
