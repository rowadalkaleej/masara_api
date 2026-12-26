using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

/// <summary>Raises <see cref="ReviewDateReached"/> once for each approved diagnosis with a review date, when that date starts on
/// the clock of the student's branch. Only for an applicant or an enrolled student, and not while a re-diagnosis is In progress or
/// Submitted: then it waits, and a run after a cancelling reminds. With a later approved diagnosis there is nothing left to
/// decide, so its date is not raised. The reminder and its event are saved together, and a second run finds the reminder.</summary>
internal sealed class ReviewRemindersJob(DiagnosisDbContext db, TodayReads today, TimeProvider clock) : IPeriodicJob
{
    public string Name => "diagnosis.review-reminders";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly latest = today.LatestAnywhere;
        IQueryable<EducationalDiagnosis> open = db.OpenEducationalDiagnoses;
        List<DueReminder> due = await db.LatestApprovedDiagnoses
            .Where(d => d.ReviewDate <= latest && !db.ReviewReminders.Any(r => r.EducationalDiagnosisId == d.Id)
                && !open.Any(o => o.StudentId == d.StudentId))
            .Select(d => new DueReminder(d.Id, d.StudentId, d.ReviewDate!.Value))
            .ToListAsync(ct);

        foreach (DueReminder reached in await today.ReachedAsync(due, ct))
        {
            db.ReviewReminders.Add(ReviewReminder.For(reached.Id, now));
            db.Outbox().Enqueue(new ReviewDateReached(Guid.CreateVersion7(), now, reached.Id, reached.StudentId));
        }

        await db.SaveChangesAsync(ct);
    }
}
