using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

/// <summary>Raises <see cref="ReDiagnosisDue"/> once for each date a re-diagnosis is due on, when that date starts on the clock of
/// the student's branch. It reminds and starts nothing. The reminder and its event are saved together, and a second run finds the
/// reminder.</summary>
internal sealed class ReDiagnosisRemindersJob(DiagnosisDbContext db, IStudentDirectory students, TodayReads today, TimeProvider clock) : IPeriodicJob
{
    public string Name => "diagnosis.re-diagnosis-reminders";

    public async Task RunAsync(CancellationToken ct)
    {
        // No clock is a whole day ahead of UTC. Which of these dates were reached is asked for each branch below.
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly latest = DateOnly.FromDateTime(now.UtcDateTime).AddDays(1);
        var due = await db.ReDiagnosisDueDates.AsNoTracking()
            .Where(d => d.DueOn <= latest && !db.ReDiagnosisReminders.Any(r => r.StudentId == d.StudentId && r.DueOn == d.DueOn))
            .Select(d => new { d.StudentId, On = d.DueOn!.Value })
            .ToListAsync(ct);

        var branches = (await students.GetAsync(due.Select(d => d.StudentId), ct)).ToDictionary(s => s.Id, s => s.BranchId);
        foreach (var inBranch in due.Where(d => branches.ContainsKey(d.StudentId)).GroupBy(d => branches[d.StudentId]))
        {
            DateOnly date = await today.InBranchAsync(inBranch.Key, ct);
            foreach (var reached in inBranch.Where(d => d.On <= date))
            {
                db.ReDiagnosisReminders.Add(ReDiagnosisReminder.For(reached.StudentId, reached.On, now));
                db.Outbox().Enqueue(new ReDiagnosisDue(Guid.CreateVersion7(), now, reached.StudentId));
            }
        }

        await db.SaveChangesAsync(ct);
    }
}