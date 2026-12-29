using Conversations.Domain;
using Iep.Contracts;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Who opens an activity request for a student, and what there is to send.</summary>
internal sealed class ActivityRequestAccess(StartingAccess starting, IFamilyActivities families)
{
    /// <summary>The student and what the family can be asked to do, for whom <see cref="StartingAccess"/> lets start a conversation.</summary>
    public async Task<Result<(StudentSummary Student, StudentFamilyActivities Offered)>> OfferedAsync(Guid studentId, CancellationToken ct)
    {
        Result<StudentSummary> found = await starting.StudentAsync(
            studentId,
            new StartingRefusals(ConversationsErrors.ActivityStudentNotFound, ConversationsErrors.ActivityRequestNotAllowed, ConversationsErrors.ActivityStudentLeft),
            ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        return (await families.GetAsync([studentId], ct)).SingleOrDefault() is not { } offered ? ConversationsErrors.NoActiveIep
            : offered.Activities.Count == 0 ? ConversationsErrors.NothingToSend
            : (found.Value!, offered);
    }
}
