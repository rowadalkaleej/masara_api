using BuildingBlocks;
using Conversations.Application.Core;
using Conversations.Domain.BranchInbox;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The guardians with access to the student, while the student is one of the children they see.</summary>
internal sealed class GuardiansSource(IStudentDirectory students, ICurrentUser currentUser) : IParticipantSource
{
    public string Key => ParticipantSources.Guardians;

    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me && (await students.GetChildrenAsync(me, ct)).Contains(studentId);

    public async Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct)
    {
        // Only those who can open the conversation now (IncludesCallerAsync).
        List<Guid> users = [];
        foreach (Guid guardian in await students.GetGuardianUsersAsync(student.Id, ct))
        {
            if ((await students.GetChildrenAsync(guardian, ct)).Contains(student.Id))
            {
                users.Add(guardian);
            }
        }

        return users;
    }
}
