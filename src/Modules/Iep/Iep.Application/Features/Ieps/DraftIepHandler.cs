using BuildingBlocks.Events;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Diagnosis.Contracts;
using Diagnosis.Contracts.EducationalDiagnoses;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

/// <summary>An Eligible diagnosis, a first one or a re-diagnosis, gives the student a Draft IEP, unless they have one: that one
/// stays as it is.</summary>
internal sealed class DraftIepHandler(IepDbContext db, IApprovedDiagnosisDirectory diagnoses, DraftIepWrites drafts, TimeProvider clock)
    : IIntegrationEventHandler<EducationalDiagnosisApproved>
{
    private const string Eligible = "Eligible";

    /// <summary>The decorator saves, in the transaction that holds the lock.</summary>
    public async Task HandleAsync(EducationalDiagnosisApproved e, CancellationToken ct)
    {
        if (e.Outcome != Eligible)
        {
            return;
        }

        await db.Database.LockAsync(IepLocks.Student, e.StudentId, ct);
        if (await db.Ieps.AnyAsync(
            i => i.StudentId == e.StudentId && (i.Status == IepStatus.Draft || i.EducationalDiagnosisId == e.EducationalDiagnosisId), ct))
        {
            return;
        }

        ApprovedDiagnosis diagnosis = (await diagnoses.GetAsync([e.EducationalDiagnosisId], ct)).Single();
        DateTimeOffset now = clock.GetUtcNow();
        IndividualPlan iep = await drafts.WriteAsync(diagnosis, e.ApprovedBy, now, ct);
        db.Ieps.Add(iep);
        db.History.Add(IepHistoryEntry.Of(
            iep.Id, IepHistoryKind.Created,
            [
                new IepChange("template", null, IepValue.Of(iep.Template)),
                .. iep.AgeRange is { } range ? [new IepChange("ageRange", null, IepValue.Of(range.Entry))] : Array.Empty<IepChange>(),
                .. iep.SessionForms.Count > 0
                    ? [new IepChange("sessionForms", null, IepValue.NamesOf(iep.SessionForms.Select(f => f.Entry)))] : Array.Empty<IepChange>(),
            ],
            e.ApprovedBy, now));
        db.Outbox().Enqueue(new IepDraftCreated(Guid.CreateVersion7(), now, iep.Id, e.StudentId, e.ApprovedBy));
    }
}

internal static class IepLocks
{
    /// <summary>Every change of the IEPs of a student takes it, before it reads what it decides on.</summary>
    public const string Student = "iep.student_ieps";
}
