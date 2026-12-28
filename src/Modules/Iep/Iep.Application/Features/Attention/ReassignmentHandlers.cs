using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Iep.Application.Features.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Attention;

/// <summary>Which open IEPs have work of somebody who cannot do it: they left the care team, or no longer work in the student's branch, as after a move of the
/// student.</summary>
internal sealed class ReassignmentReads(IepDbContext db, CareTeamReads careTeams)
{
    /// <summary>Those of these students that have an objective that is worked on with such a person, or a session service of an Active IEP that still
    /// runs.</summary>
    /// <param name="clocks">By student.</param>
    public async Task<IReadOnlySet<Guid>> WaitingAsync(
        IReadOnlyCollection<StudentSummary> students, IReadOnlyDictionary<Guid, BranchClock> clocks, CancellationToken ct)
    {
        Guid[] ids = [.. students.Select(s => s.Id)];
        var responsible = await db.Ieps.Where(i => ids.Contains(i.StudentId) && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active))
            .SelectMany(i => i.Objectives, (i, o) => new { i.Id, i.StudentId, o.Status, o.ResponsibleId })
            .Where(o => o.ResponsibleId != null && o.Status != IepObjectiveStatus.Mastered && o.Status != IepObjectiveStatus.Stopped)
            .Select(o => new { o.Id, o.StudentId, UserId = o.ResponsibleId!.Value }).Distinct().ToListAsync(ct);
        var services = await db.SessionServices.AsNoTracking()
            .Join(db.Ieps.Where(i => ids.Contains(i.StudentId) && i.Status == IepStatus.Active), s => s.IepId, i => i.Id, (s, i) => new { Service = s, i.StudentId })
            .ToListAsync(ct);
        ILookup<Guid, Guid> withAccess = await careTeams.WithAccessAsync(students, ct);
        return responsible.Where(o => !withAccess[o.StudentId].Contains(o.UserId)).Select(o => o.Id)
            .Concat(services.Where(s => !s.Service.HasEnded(clocks[s.StudentId].Today) && !withAccess[s.StudentId].Contains(s.Service.ProviderId))
                .Select(s => s.Service.IepId))
            .ToHashSet();
    }
}

/// <summary>Keeps since when an IEP has something to reassign. No event tells of every way in which somebody loses their access, so it goes by what it finds. Only for
/// an applicant or an enrolled student. Each student is a command of its own, which looks again after the lock: a second run or a second host has nothing left to do,
/// and one that fails holds up no other.</summary>
internal sealed partial class ReassignmentsJob(
    IepDbContext db, IStudentDirectory students, ReassignmentReads reassignments, BranchDateReads dates, IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<ReassignmentsJob> logger) : IPeriodicJob
{
    public string Name => "iep.reassignments";

    public async Task RunAsync(CancellationToken ct)
    {
        IQueryable<Guid> kept = db.ReassignmentNotices.Select(n => n.IepId);
        var ieps = await db.Ieps.Where(i => i.Status == IepStatus.Draft || i.Status == IepStatus.Active || kept.Contains(i.Id))
            .Select(i => new { i.Id, i.StudentId, IsKept = kept.Contains(i.Id) }).ToListAsync(ct);
        StudentSummary[] atSchool = [.. (await students.GetAsync(ieps.Select(i => i.StudentId), ct)).Where(s => s.IsApplicantOrEnrolled)];
        IReadOnlySet<Guid> waiting = await reassignments.WaitingAsync(atSchool, await dates.ClocksOfAsync(atSchool, clock.GetUtcNow(), ct), ct);
        foreach (Guid student in ieps.Where(i => i.IsKept != waiting.Contains(i.Id)).Select(i => i.StudentId).Distinct())
        {
            try
            {
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICommandHandler<FollowReassignmentsCommand>>()
                    .HandleAsync(new FollowReassignmentsCommand(student), ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                LogFailed(logger, student, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Looking for work to reassign on the IEPs of student {StudentId} failed; it is tried again on the next run.")]
    private static partial void LogFailed(ILogger logger, Guid studentId, Exception exception);
}

/// <summary>Nobody asks for it over HTTP, so it is not in the Contracts.</summary>
internal sealed record FollowReassignmentsCommand(Guid StudentId) : ICommand;

internal sealed class FollowReassignmentsHandler(
    IepDbContext db, IStudentDirectory students, ReassignmentReads reassignments, BranchDateReads dates, TimeProvider clock)
    : ICommandHandler<FollowReassignmentsCommand>
{
    public async Task<Result> HandleAsync(FollowReassignmentsCommand command, CancellationToken ct = default)
    {
        await db.Database.LockAsync(IepLocks.Student, command.StudentId, ct);
        DateTimeOffset now = clock.GetUtcNow();
        StudentSummary[] student = [.. (await students.GetAsync([command.StudentId], ct)).Where(s => s.IsApplicantOrEnrolled)];
        IReadOnlySet<Guid> waiting = await reassignments.WaitingAsync(student, await dates.ClocksOfAsync(student, now, ct), ct);
        List<ReassignmentNotice> kept = await db.ReassignmentNotices
            .Where(n => db.Ieps.Any(i => i.Id == n.IepId && i.StudentId == command.StudentId)).ToListAsync(ct);
        db.ReassignmentNotices.RemoveRange(kept.Where(n => !waiting.Contains(n.IepId)));
        db.ReassignmentNotices.AddRange(waiting.Except(kept.Select(n => n.IepId)).Select(iep => ReassignmentNotice.For(iep, now)));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
