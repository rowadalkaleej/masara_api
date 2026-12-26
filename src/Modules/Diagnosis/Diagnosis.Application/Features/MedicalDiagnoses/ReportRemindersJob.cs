using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

/// <summary>Raises <see cref="ReportExpectedDateReached"/> once for each date a report was expected on, when that date starts
/// on the clock of the student's branch and the report is still owed. Only for an applicant or an enrolled student. The reminder
/// and its event are saved together, and a second run finds the reminder.</summary>
internal sealed class ReportRemindersJob(DiagnosisDbContext db, IStudentDirectory students, TodayReads today, TimeProvider clock) : IPeriodicJob
{
    public string Name => "diagnosis.report-reminders";

    public async Task RunAsync(CancellationToken ct)
    {
        // No clock is a whole day ahead of UTC. Which of these dates were reached is asked for each branch below.
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly latest = DateOnly.FromDateTime(now.UtcDateTime).AddDays(1);
        var expected = await db.MedicalDiagnoses.AsNoTracking()
            .Where(d => d.State == MedicalDiagnosisState.Current && !d.ReportNotRequired && d.ReportExpectedOn <= latest
                && !db.MedicalFiles.Any(f => f.MedicalDiagnosisId == d.Id && f.Kind == MedicalFileKind.Report)
                && !db.ReportReminders.Any(r => r.MedicalDiagnosisId == d.Id && r.ExpectedOn == d.ReportExpectedOn))
            .Select(d => new { d.Id, d.StudentId, On = d.ReportExpectedOn!.Value })
            .ToListAsync(ct);

        var branches = (await students.GetAsync(expected.Select(e => e.StudentId), ct)).Where(s => s.IsApplicantOrEnrolled)
            .ToDictionary(s => s.Id, s => s.BranchId);
        foreach (var inBranch in expected.Where(e => branches.ContainsKey(e.StudentId)).GroupBy(e => branches[e.StudentId]))
        {
            DateOnly date = await today.InBranchAsync(inBranch.Key, ct);
            foreach (var reached in inBranch.Where(e => e.On <= date))
            {
                db.ReportReminders.Add(ReportReminder.For(reached.Id, reached.On, now));
                db.Outbox().Enqueue(new ReportExpectedDateReached(Guid.CreateVersion7(), now, reached.Id, reached.StudentId));
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
