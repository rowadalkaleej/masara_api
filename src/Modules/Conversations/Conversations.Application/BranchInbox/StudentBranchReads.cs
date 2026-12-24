using Organization.Contracts.Directory;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Whether a guardian can write about the student now. No Supervisor reaches a deactivated branch, the Head
/// Supervisor included, so nobody could answer.</summary>
internal sealed class StudentBranchReads(IStudentDirectory students, IBranchDirectory branches)
{
    /// <summary>For a student who exists: ask once the caller is known to have access.</summary>
    public async Task<bool> IsActiveAsync(Guid studentId, CancellationToken ct)
    {
        StudentSummary student = (await students.GetAsync([studentId], ct)).Single();
        return await branches.GetAsync(student.BranchId, ct) is { IsActive: true };
    }
}
