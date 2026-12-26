using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Raises <see cref="IepActivationNear"/> once for each Draft IEP, when the day <see cref="ActivationReminder.DaysBefore"/>
/// days before its "activate by" date starts on the clock of the student's branch. Only for an applicant or an enrolled student.
/// The reminder and its event are saved together, and a second run finds the reminder.</summary>
internal sealed class ActivationRemindersJob(IepDbContext db, IStudentDirectory students, BranchDateReads dates, TimeProvider clock) : IPeriodicJob
{
    public string Name => "iep.activation-reminders";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();

        // No clock is a whole day ahead of UTC.
        DateOnly latest = DateOnly.FromDateTime(now.UtcDateTime).AddDays(1 + ActivationReminder.DaysBefore);
        var due = await db.Ieps.AsNoTracking()
            .Where(i => i.Status == IepStatus.Draft && i.ActivateBy <= latest && !db.ActivationReminders.Any(r => r.IepId == i.Id))
            .Select(i => new { i.Id, i.StudentId, i.ActivateBy }).ToListAsync(ct);
        var branches = (await students.GetAsync(due.Select(d => d.StudentId), ct)).Where(s => s.IsApplicantOrEnrolled).ToDictionary(s => s.Id, s => s.BranchId);
        foreach (var inBranch in due.Where(d => branches.ContainsKey(d.StudentId)).GroupBy(d => branches[d.StudentId]))
        {
            DateOnly reminded = BranchDateReads.DateIn(await dates.ZoneAsync(inBranch.Key, ct), now).AddDays(ActivationReminder.DaysBefore);
            foreach (var iep in inBranch.Where(d => d.ActivateBy <= reminded))
            {
                db.ActivationReminders.Add(ActivationReminder.For(iep.Id, now));
                db.Outbox().Enqueue(new IepActivationNear(Guid.CreateVersion7(), now, iep.Id, iep.StudentId));
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
