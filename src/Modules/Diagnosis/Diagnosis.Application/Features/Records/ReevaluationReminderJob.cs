using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Configuration.Contracts.Settings;
using Diagnosis.Contracts;
using Diagnosis.Domain;
using Diagnosis.Domain.Records;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features.Records;

/// <summary>Reminds the branch's verifiers once when a confirmed diagnosis's re-evaluation date or report validity
/// comes within the branch's reminder days (A7). A changed date clears <c>LastReminderOn</c>, so the new date is
/// reminded again. Idempotent: a reminded record is skipped.</summary>
internal sealed class ReevaluationReminderJob(DiagnosisDbContext db, ISettingsReader settings, TimeProvider clock) : IPeriodicJob
{
    public string Name => "diagnosis.reevaluation-reminders";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        DateOnly furthest = today.AddDays(180);
        List<StudentDiagnosis> due = await db.StudentDiagnoses
            .Where(s => s.Status == DiagnosisStatus.Confirmed && s.LastReminderOn == null
                && (s.ReevaluateOn != null && s.ReevaluateOn <= furthest || s.ReportValidUntil != null && s.ReportValidUntil <= furthest))
            // Soonest first, so a backlog of later dates never keeps due ones out of the batch.
            .OrderBy(s => s.ReevaluateOn ?? s.ReportValidUntil).ThenBy(s => s.ReportValidUntil)
            .Take(1000).ToListAsync(ct);
        if (due.Count == 0)
        {
            return;
        }

        Guid[] ids = [.. due.Select(d => d.DiagnosisId).Distinct()];
        var names = await db.Diagnoses.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => new { d.NameAr, d.NameEn }, ct);
        Dictionary<Guid, int> days = [];
        foreach (StudentDiagnosis record in due)
        {
            if (!days.TryGetValue(record.CurrentBranchId, out int within))
            {
                within = await settings.GetEffectiveAsync<int>(DiagnosisSettings.ReminderDays, SettingScope.ForBranch(record.CurrentBranchId), ct);
                days[record.CurrentBranchId] = within;
            }

            DateOnly dueOn = Earliest(record.ReevaluateOn, record.ReportValidUntil);
            if (dueOn > today.AddDays(within))
            {
                continue;
            }

            record.Reminded(today);
            var name = names[record.DiagnosisId];
            db.Outbox().Enqueue(new ReevaluationDue(Guid.CreateVersion7(), now, record.Id, record.StudentId, record.CurrentBranchId, name.NameAr, name.NameEn, dueOn));
        }

        await db.SaveChangesAsync(ct);
    }

    private static DateOnly Earliest(DateOnly? a, DateOnly? b) =>
        (a, b) switch
        {
            ({ } x, { } y) => x < y ? x : y,
            ({ } x, null) => x,
            (null, { } y) => y,
            _ => DateOnly.MaxValue,
        };
}
