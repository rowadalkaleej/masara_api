using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

/// <summary>Raises <see cref="ReDiagnosisDue"/> once for each date a re-diagnosis is due on, when that date starts on the clock of
/// the student's branch. Only for an applicant or an enrolled student, and not while a diagnosis is In progress or Submitted:
/// then it waits, and a run after a cancelling reminds. It reminds and starts nothing. The reminder and its event are saved
/// together, and a second run finds the reminder.</summary>
internal sealed class ReDiagnosisRemindersJob(DiagnosisDbContext db, TodayReads today, TimeProvider clock) : IPeriodicJob
{
    public string Name => "diagnosis.re-diagnosis-reminders";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly latest = today.LatestAnywhere;
        IQueryable<EducationalDiagnosis> open = db.OpenEducationalDiagnoses;
        List<DueReminder> due = await db.ReDiagnosisDueDates.AsNoTracking()
            .Where(d => d.DueOn <= latest && !db.ReDiagnosisReminders.Any(r => r.StudentId == d.StudentId && r.DueOn == d.DueOn)
                && !open.Any(o => o.StudentId == d.StudentId))
            .Select(d => new DueReminder(d.StudentId, d.StudentId, d.DueOn!.Value))
            .ToListAsync(ct);

        foreach (DueReminder reached in await today.ReachedAsync(due, ct))
        {
            db.ReDiagnosisReminders.Add(ReDiagnosisReminder.For(reached.StudentId, reached.On, now));
            db.Outbox().Enqueue(new ReDiagnosisDue(Guid.CreateVersion7(), now, reached.StudentId));
        }

        await db.SaveChangesAsync(ct);
    }
}