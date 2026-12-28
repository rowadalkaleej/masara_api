using Conversations.Application.Core;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Iep.Contracts;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Who opens an activity request for a student, and what there is to send.</summary>
internal sealed class ActivityRequestAccess(IEnumerable<IParticipantSource> sources, IStudentDirectory students, IFamilyActivities families)
{
    /// <summary>The student and what the family can be asked to do, for a Supervisor of the student's branch and the Head Supervisor. Everyone else who
    /// would have a part in a conversation about the student is told that they may not; for the others there is no such student.</summary>
    public async Task<Result<(StudentSummary Student, StudentFamilyActivities Offered)>> OfferedAsync(Guid studentId, CancellationToken ct)
    {
        if ((await students.GetAsync([studentId], ct)).SingleOrDefault() is not { } student)
        {
            return ConversationsErrors.ActivityStudentNotFound;
        }

        if (!await sources.Single(s => s.Key == ParticipantSources.Supervisors).IncludesCallerAsync(studentId, ct))
        {
            foreach (IParticipantSource source in sources)
            {
                if (await source.IncludesCallerAsync(studentId, ct) || await source.StillReadsAsync(studentId, ct))
                {
                    return ConversationsErrors.ActivityRequestNotAllowed;
                }
            }

            return ConversationsErrors.ActivityStudentNotFound;
        }

        if (!student.IsApplicantOrEnrolled)
        {
            return ConversationsErrors.ActivityStudentLeft;
        }

        if (student.IsSuspended)
        {
            return ConversationsErrors.StudentSuspended;
        }

        return (await families.GetAsync([studentId], ct)).SingleOrDefault() is not { } offered ? ConversationsErrors.NoActiveIep
            : offered.Activities.Count == 0 ? ConversationsErrors.NothingToSend
            : (student, offered);
    }
}
