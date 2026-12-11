using BuildingBlocks.Events;
using Diagnosis.Domain;
using Diagnosis.Domain.Evaluations;
using Diagnosis.Domain.Records;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts.Enrolments;

namespace Diagnosis.Application.Features.Records;

/// <summary>
/// A student moved to another branch (review 2026-12-11, finding 1): the student's diagnoses and running evaluations
/// follow, so the old branch's reports, reminders and home lists stop showing the student and the new branch's start to.
/// Finished evaluations keep the branch they ran in. Idempotent: a second delivery finds nothing left to move.
/// </summary>
internal sealed class StudentMovedHandler(DiagnosisDbContext db) : IIntegrationEventHandler<StudentMoved>
{
    public async Task HandleAsync(StudentMoved e, CancellationToken ct)
    {
        List<StudentDiagnosis> records = await db.StudentDiagnoses
            .Where(r => r.StudentId == e.StudentId && r.CurrentBranchId != e.ToBranchId).ToListAsync(ct);
        foreach (StudentDiagnosis record in records)
        {
            record.FollowStudent(e.ToBranchId);
        }

        List<Evaluation> open = await db.Evaluations.IgnoreAutoIncludes()
            .Where(x => x.StudentId == e.StudentId && x.BranchId != e.ToBranchId
                && (x.Status == EvaluationStatus.InProgress || x.Status == EvaluationStatus.Submitted))
            .ToListAsync(ct);
        foreach (Evaluation evaluation in open)
        {
            evaluation.FollowStudent(e.ToBranchId);
        }

        if (records.Count + open.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
