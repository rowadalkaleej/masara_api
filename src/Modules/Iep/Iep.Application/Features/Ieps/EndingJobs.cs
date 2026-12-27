using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Raises <see cref="IepNoticeStarted"/> once for each end date of an Active IEP, when its notice period starts on the clock of the
/// student's branch. When it did not run that day it does so on its next run, also in the grace period. Only for an applicant or an enrolled
/// student. The notice and its event are saved together, and a second run finds the notice.</summary>
internal sealed class EndNoticesJob(IepDbContext db, IStudentDirectory students, BranchDateReads dates, TimeProvider clock) : IPeriodicJob
{
    public string Name => "iep.end-notices";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly latest = BranchDateReads.LatestDate(now);
        List<IndividualPlan> due = await db.Ieps.AsNoTracking()
            .Where(i => i.Status == IepStatus.Active && i.EndDate!.Value.AddDays(-i.NoticeDays) <= latest
                && !db.EndNotices.Any(n => n.IepId == i.Id && n.EndDate == i.EndDate)).ToListAsync(ct);
        IReadOnlyDictionary<Guid, DateOnly> today = await dates.TodayOfAsync(
            (await students.GetAsync(due.Select(i => i.StudentId), ct)).Where(s => s.IsApplicantOrEnrolled), now, ct);

        // One whose grace period ran out meanwhile is Completed in the same round.
        foreach (IndividualPlan iep in due.Where(i => today.TryGetValue(i.StudentId, out DateOnly day) && i.PeriodOn(day) is not null && !i.IsOver(day)))
        {
            db.EndNotices.Add(EndNotice.For(iep.Id, iep.EndDate!.Value, now));
            db.Outbox().Enqueue(new IepNoticeStarted(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, iep.EndDate.Value));
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Completes every Active IEP whose grace period ran out, also of a student who left. Each is a command of its own, which looks again
/// before it changes anything: running twice changes nothing more, and one that fails holds up no other and is tried again on the next run.
/// Until the job ran, the IEP is Active and can still be extended. Nothing is dated back.</summary>
internal sealed partial class EndedIepsJob(
    IepDbContext db, IStudentDirectory students, BranchDateReads dates, IServiceScopeFactory scopes, TimeProvider clock, ILogger<EndedIepsJob> logger) : IPeriodicJob
{
    public string Name => "iep.completions";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly latest = BranchDateReads.LatestDate(now);
        List<IndividualPlan> past = await db.Ieps.AsNoTracking().Where(i => i.Status == IepStatus.Active && i.EndDate < latest)
            .OrderBy(i => i.EndDate).ThenBy(i => i.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, DateOnly> today = await dates.TodayOfAsync(await students.GetAsync(past.Select(i => i.StudentId), ct), now, ct);
        foreach (IndividualPlan iep in past.Where(i => today.TryGetValue(i.StudentId, out DateOnly day) && i.IsOver(day)))
        {
            try
            {
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICommandHandler<CompleteEndedIepCommand>>().HandleAsync(new CompleteEndedIepCommand(iep.Id), ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                LogFailed(logger, iep.Id, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Completing IEP {IepId} failed; it is tried again on the next run.")]
    private static partial void LogFailed(ILogger logger, Guid iepId, Exception exception);
}

/// <summary>Completes the IEP by itself, if its grace period is over. Nobody asks for it over HTTP, so it is not in the Contracts.</summary>
internal sealed record CompleteEndedIepCommand(Guid IepId) : ICommand;

internal sealed class CompleteEndedIepHandler(IepDbContext db, IStudentDirectory students, BranchDateReads dates, IepEndWrites ends, TimeProvider clock)
    : ICommandHandler<CompleteEndedIepCommand>
{
    public async Task<Result> HandleAsync(CompleteEndedIepCommand command, CancellationToken ct = default)
    {
        Guid studentId = await db.Ieps.Where(i => i.Id == command.IepId).Select(i => i.StudentId).SingleAsync(ct);
        await db.Database.LockAsync(IepLocks.Student, studentId, ct);
        IndividualPlan iep = await db.Ieps.Include(i => i.Objectives).SingleAsync(i => i.Id == command.IepId, ct);
        StudentSummary student = (await students.GetAsync([studentId], ct)).Single();
        DateTimeOffset now = clock.GetUtcNow();
        if (iep.IsOver(BranchDateReads.DateIn(await dates.ZoneAsync(student.BranchId, ct), now)))
        {
            await ends.EndAsync(iep, student, IepEndKind.ByItself, null, null, now, ct);
        }

        return Result.Success();
    }
}
