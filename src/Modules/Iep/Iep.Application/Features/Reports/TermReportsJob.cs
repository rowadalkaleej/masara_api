using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Education.Contracts;
using Iep.Application.Features.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Reports;

/// <summary>Prepares the report of each term for every IEP that was Active on its last day, once, from the day after the last day of the term for
/// <see cref="TermReport.DaysAfter"/> days, on the clock of the student's branch. An IEP without a Complete session in the period is looked at again on each
/// run. One can have been Completed meanwhile, also in the same round: which job comes first makes no difference. A Cancelled one has no reports. Each is a
/// command of its own, which looks again before it changes anything: one that fails holds up no other and is tried again on the next run.</summary>
internal sealed partial class TermReportsJob(
    IepDbContext db, IStudentDirectory students, IEducationDirectory education, BranchDateReads dates, IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<TermReportsJob> logger) : IPeriodicJob
{
    public string Name => "iep.term-reports";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        (DateOnly earliest, DateOnly latest) = (BranchDateReads.EarliestDate(now), BranchDateReads.LatestDate(now));

        // Those of a year that was closed meanwhile are among them.
        foreach (TermSummary term in (await education.GetTermsBegunByAsync(latest, ct))
            .Where(t => t.EndDate < latest && t.EndDate.AddDays(TermReport.DaysAfter) >= earliest))
        {
            (Guid termId, DateOnly first, DateOnly last) = (term.Id, term.StartDate, term.EndDate);

            // The last day of the term begins nowhere before this. The day in the branch decides.
            DateTimeOffset since = new(last.AddDays(-1), TimeOnly.MinValue, TimeSpan.Zero);
            var due = await db.Ieps.AsNoTracking()
                .Where(i => (i.Status == IepStatus.Active || i.Status == IepStatus.Completed && i.EndedAt >= since)
                    && !db.ProgressReports.Any(r => r.IepId == i.Id && r.TermId == termId)
                    && db.SessionServices.Any(v => v.IepId == i.Id && db.Sessions.Any(s => s.SessionServiceId == v.Id && s.Status == SessionStatus.Complete
                        && s.HeldDate >= first && s.HeldDate <= last && s.HeldDate >= i.StartDate && s.HeldDate <= i.EndDate!.Value.AddDays(i.GraceDays))))
                .Select(i => new { i.Id, i.StudentId, i.EndedAt }).ToListAsync(ct);
            IReadOnlyDictionary<Guid, BranchClock> clocks = await dates.ClocksOfAsync(await students.GetAsync(due.Select(d => d.StudentId), ct), now, ct);
            foreach (var iep in due.Where(d => clocks.TryGetValue(d.StudentId, out BranchClock? branch)
                && TermReport.IsDue(last, branch.Today) && TermReport.Covers(last, branch.DateOf(d.EndedAt))))
            {
                try
                {
                    await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<ICommandHandler<PrepareTermReportCommand>>()
                        .HandleAsync(new PrepareTermReportCommand(iep.Id, termId), ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    LogFailed(logger, iep.Id, termId, ex);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Preparing the report of IEP {IepId} on term {TermId} failed; it is tried again on the next run.")]
    private static partial void LogFailed(ILogger logger, Guid iepId, Guid termId, Exception exception);
}

/// <summary>Prepares the report of the term, if it is due and was never prepared. Nobody asks for it over HTTP, so it is not in the Contracts.</summary>
internal sealed record PrepareTermReportCommand(Guid IepId, Guid TermId) : ICommand;

internal sealed class PrepareTermReportHandler(
    IepDbContext db, IStudentDirectory students, IEducationDirectory education, BranchDateReads dates, SystemReportWrites reports, TimeProvider clock)
    : ICommandHandler<PrepareTermReportCommand>
{
    public async Task<Result> HandleAsync(PrepareTermReportCommand command, CancellationToken ct = default)
    {
        if (await db.Ieps.Where(i => i.Id == command.IepId).Select(i => (Guid?)i.StudentId).SingleOrDefaultAsync(ct) is not { } studentId)
        {
            return Result.Success();
        }

        // Whatever it goes by is read after the lock: the student can have been erased, the IEP have ended, or another run have prepared it.
        await db.Database.LockAsync(IepLocks.Student, studentId, ct);
        if (await db.Ieps.AsNoTracking().SingleOrDefaultAsync(
                i => i.Id == command.IepId && (i.Status == IepStatus.Active || i.Status == IepStatus.Completed), ct) is not { } iep
            || await db.ProgressReports.AnyAsync(r => r.IepId == command.IepId && r.TermId == command.TermId, ct)
            || (await education.GetTermsByIdAsync([command.TermId], ct)).SingleOrDefault() is not { } term)
        {
            return Result.Success();
        }

        StudentSummary student = (await students.GetAsync([studentId], ct)).Single();
        BranchClock branch = await dates.ClockAsync(student, ct);
        if (TermReport.IsDue(term.EndDate, branch.Today) && TermReport.Covers(term.EndDate, branch.DateOf(iep.EndedAt))
            && TermReport.PeriodOf(term.StartDate, term.EndDate, iep.StartDate!.Value, iep.LastSessionDay!.Value) is { } period)
        {
            AcademicYearSummary year = (await education.GetYearsAsync([term.AcademicYearId], ct)).Single();
            await reports.PrepareAsync(
                iep.Id, ReportKind.Term, new PickedTerm(term.Id, new(term.NameAr, term.NameEn), new(year.NameAr, year.NameEn)), period, null,
                clock.GetUtcNow(), ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}
