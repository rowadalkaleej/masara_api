using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Education.Contracts;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Raises <see cref="IepTermEndNear"/> once for each Active IEP and term, from the day <see cref="ReviewReminder.DaysBefore"/> days before the
/// term's last day to that day, on the clock of the student's branch. So an IEP that is activated in these days gets it too, and nothing is said
/// of a term that is over. Only for an applicant or an enrolled student. The reminder and its event are saved together, and a second run finds the
/// reminder.</summary>
internal sealed class ReviewRemindersJob(
    IepDbContext db, IStudentDirectory students, CalendarReads calendar, BranchDateReads dates, TimeProvider clock) : IPeriodicJob
{
    public string Name => "iep.review-reminders";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        (DateOnly earliest, DateOnly latest) = (BranchDateReads.EarliestDate(now), BranchDateReads.LatestDate(now));
        foreach (TermSummary term in (await calendar.CurrentAsync(ct)).Terms.Where(t => ReviewReminder.FirstDay(t.EndDate) <= latest && t.EndDate >= earliest))
        {
            var due = await db.Ieps.AsNoTracking()
                .Where(i => i.Status == IepStatus.Active && !db.ReviewReminders.Any(r => r.IepId == i.Id && r.TermId == term.Id))
                .Select(i => new { i.Id, i.StudentId }).ToListAsync(ct);
            IReadOnlyDictionary<Guid, DateOnly> today = await dates.TodayOfAsync(
                (await students.GetAsync(due.Select(d => d.StudentId), ct)).Where(s => s.IsApplicantOrEnrolled), now, ct);
            foreach (var iep in due.Where(d => today.TryGetValue(d.StudentId, out DateOnly day) && ReviewReminder.IsNear(term.EndDate, day)))
            {
                db.ReviewReminders.Add(ReviewReminder.For(iep.Id, term.Id, term.EndDate, now));
                db.Outbox().Enqueue(new IepTermEndNear(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, term.Id, term.EndDate));
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
