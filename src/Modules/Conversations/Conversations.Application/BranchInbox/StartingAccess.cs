using BuildingBlocks;
using Conversations.Application.Core;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>What a kind of conversation answers to who may not start one.</summary>
internal sealed record StartingRefusals(Error NotFound, Error NotAllowed, Error StudentLeft);

/// <summary>Who starts a conversation with the guardians of a student from the side of the school.</summary>
internal sealed class StartingAccess(IEnumerable<IParticipantSource> sources, IStudentDirectory students, PortalReads portal, ICurrentUser currentUser)
{
    /// <summary>The student, for a Supervisor of the student's branch and the Head Supervisor. Everyone else who would have a part in a conversation about the
    /// student is told that they may not; for the others there is no such student.</summary>
    public async Task<Result<StudentSummary>> StudentAsync(Guid studentId, StartingRefusals refusals, CancellationToken ct)
    {
        if ((await students.GetAsync([studentId], ct)).SingleOrDefault() is not { } student)
        {
            return refusals.NotFound;
        }

        if (!await sources.Single(s => s.Key == ParticipantSources.Supervisors).IncludesCallerAsync(studentId, ct))
        {
            foreach (IParticipantSource source in sources)
            {
                if (await source.IncludesCallerAsync(studentId, ct) || await source.StillReadsAsync(studentId, ct))
                {
                    return refusals.NotAllowed;
                }
            }

            return refusals.NotFound;
        }

        return !student.IsApplicantOrEnrolled ? refusals.StudentLeft
            : student.IsSuspended ? ConversationsErrors.StudentSuspended
            : student;
    }

    /// <summary>The same for a Question, which needs a guardian who can read it.</summary>
    public async Task<Result<StudentSummary>> StudentToWriteAboutAsync(Guid studentId, CancellationToken ct)
    {
        Result<StudentSummary> found = await StudentAsync(
            studentId, new StartingRefusals(ConversationsErrors.StudentNotFound, ConversationsErrors.StartingNotAllowed, ConversationsErrors.StudentLeft), ct);
        if (found.IsFailure)
        {
            return found;
        }

        if (await portal.IsClosedAsync(ct))
        {
            return ConversationsErrors.GuardianPortalClosed;
        }

        // A Supervisor who is a guardian of the student too does not write to themselves.
        return (await sources.Single(s => s.Key == ParticipantSources.Guardians).GetUsersToTellAsync(found.Value!, ct)).Any(g => g != currentUser.UserId)
            ? found
            : ConversationsErrors.NoGuardian;
    }
}
