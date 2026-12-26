using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

/// <summary>Raises <see cref="ReviewDateReached"/> once for each approved diagnosis with a review date, when that date starts on
/// the clock of the student's branch. The reminder and its event are saved together, and a second run finds the
/// reminder. With a later approved diagnosis there is nothing left to decide, so its date is not raised.</summary>
internal sealed class ReviewRemindersJob(DiagnosisDbContext db, IStudentDirectory students, TodayReads today, TimeProvider clock) : IPeriodicJob
{
    public string Name => "diagnosis.review-reminders";

    public async Task RunAsync(CancellationToken ct)
    {
        // No clock is a whole day ahead of UTC. Which of these dates were reached is asked for each branch below.
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly latest = DateOnly.FromDateTime(now.UtcDateTime).AddDays(1);
        var due = await db.EducationalDiagnoses.AsNoTracking()
            .Where(d => d.State == EducationalDiagnosisState.Approved && d.ReviewDate <= latest && !db.ReviewReminders.Any(r => r.EducationalDiagnosisId == d.Id)
                && !db.EducationalDiagnoses.Any(o => o.StudentId == d.StudentId && o.State == EducationalDiagnosisState.Approved && o.ApprovedAt > d.ApprovedAt))
            .Select(d => new { d.Id, d.StudentId, On = d.ReviewDate!.Value })
            .ToListAsync(ct);

        var branches = (await students.GetAsync(due.Select(d => d.StudentId), ct)).ToDictionary(s => s.Id, s => s.BranchId);
        foreach (var inBranch in due.Where(d => branches.ContainsKey(d.StudentId)).GroupBy(d => branches[d.StudentId]))
        {
            DateOnly date = await today.InBranchAsync(inBranch.Key, ct);
            foreach (var reached in inBranch.Where(d => d.On <= date))
            {
                db.ReviewReminders.Add(ReviewReminder.For(reached.Id, now));
                db.Outbox().Enqueue(new ReviewDateReached(Guid.CreateVersion7(), now, reached.Id, reached.StudentId));
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
