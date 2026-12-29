using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using Iep.Application.Features.Schedules;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Who is responsible for the objectives does not move by it. The session keeps its day, so the substitute needs time on it. In an approved week it is a
/// change of that, and both are told; else nobody is.</summary>
internal sealed class SetSubstituteHandler(
    SessionEditWrites edits, SessionRecordReads records, ClassScheduleWrites schedules, HolderChangeWrites holders, CareTeamReads careTeams,
    BranchDateReads dates)
    : ICommandHandler<SetSubstituteCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(SetSubstituteCommand command, CancellationToken ct = default)
    {
        // The lock of the branch comes before that of the student, who can move until both are taken.
        Guid? branchId = await schedules.LockBranchOfAsync(await records.IepOfAsync(command.SessionId, ct), ct);
        Result<SessionToChange> found = await edits.FindToChangeAsync(
            command.SessionId, command.ExpectedVersion, s => s.SubstituteRefusal, alsoEnded: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Session session = found.Value!.Session;
        StudentSummary student = found.Value.Rights.Student!;
        if (student.BranchId != branchId)
        {
            return ConcurrencyErrors.Conflict;
        }

        (Guid? before, Guid? next) = (session.SubstituteId, command.UserId);
        if (next == session.ProviderId)
        {
            return IepErrors.SubstituteIsProvider;
        }

        if (next is { } user && !(await careTeams.WithAccessAsync(student, ct)).Contains(user))
        {
            return IepErrors.SubstituteNotOnCareTeam;
        }

        if (next != before)
        {
            if (next is { } comes && await holders.RefusalAsync(student, session, comes, ct) is { } refused)
            {
                return refused;
            }

            Guid heldBefore = session.HolderId;
            session.SetSubstitute(next, await dates.TodayAsync(student, ct));
            await holders.FollowAsync(student, found.Value.On.Service, [(session, heldBefore)], ct);
            await edits.LogSubstituteAsync(found.Value, before, ct);
        }

        return await edits.SaveAsync(found.Value, ct);
    }
}
