using Students.Contracts;

namespace Integration.Tests.Conversations;

/// <summary>What happens when somebody asks about a user: nothing, or whatever the test puts here (it fails, or waits).</summary>
internal sealed class StudentsTrouble
{
    public Func<Guid, Task> WhenAskedAbout { get; set; } = _ => Task.CompletedTask;
}

/// <summary>The real students, with the trouble a test makes when a user's children are asked for.</summary>
internal sealed class UnreliableStudents(IStudentDirectory real, StudentsTrouble trouble) : IStudentDirectory
{
    public async Task<IReadOnlySet<Guid>> GetChildrenAsync(Guid guardianUserId, CancellationToken ct = default)
    {
        await trouble.WhenAskedAbout(guardianUserId);
        return await real.GetChildrenAsync(guardianUserId, ct);
    }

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

    public Task<IReadOnlyList<Guid>> GetGuardianUsersAsync(Guid studentId, CancellationToken ct = default) => real.GetGuardianUsersAsync(studentId, ct);

    public Task<IReadOnlyList<Guid>> GetGuardiansSeeingAsync(Guid studentId, CancellationToken ct = default) => real.GetGuardiansSeeingAsync(studentId, ct);

    public Task<IReadOnlySet<Guid>> GetIdsInBranchAsync(Guid branchId, CancellationToken ct = default) => real.GetIdsInBranchAsync(branchId, ct);

    public Task<EnrolmentSummary?> GetEnrolmentAsync(Guid enrolmentId, CancellationToken ct = default) => real.GetEnrolmentAsync(enrolmentId, ct);
}
