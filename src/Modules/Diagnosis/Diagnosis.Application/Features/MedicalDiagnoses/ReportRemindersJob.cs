using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

/// <summary>Raises <see cref="ReportExpectedDateReached"/> once for each date a report was expected on, when that date starts
/// on the clock of the student's branch and the report is still owed. Only for an applicant or an enrolled student. The reminder
/// and its event are saved together, and a second run finds the reminder.</summary>
internal sealed class ReportRemindersJob(DiagnosisDbContext db, TodayReads today, TimeProvider clock) : IPeriodicJob
{
    public string Name => "diagnosis.report-reminders";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly latest = today.LatestAnywhere;
        List<DueReminder> due = await db.MedicalDiagnoses.AsNoTracking()
            .Where(d => d.State == MedicalDiagnosisState.Current && !d.ReportNotRequired && d.ReportExpectedOn <= latest
                && !db.MedicalFiles.Any(f => f.MedicalDiagnosisId == d.Id && f.Kind == MedicalFileKind.Report)
                && !db.ReportReminders.Any(r => r.MedicalDiagnosisId == d.Id && r.ExpectedOn == d.ReportExpectedOn))
            .Select(d => new DueReminder(d.Id, d.StudentId, d.ReportExpectedOn!.Value))
            .ToListAsync(ct);

        foreach (DueReminder reached in await today.ReachedAsync(due, ct))
        {
            db.ReportReminders.Add(ReportReminder.For(reached.Id, reached.On, now));
            db.Outbox().Enqueue(new ReportExpectedDateReached(Guid.CreateVersion7(), now, reached.Id, reached.StudentId));
        }

        await db.SaveChangesAsync(ct);
    }
}
