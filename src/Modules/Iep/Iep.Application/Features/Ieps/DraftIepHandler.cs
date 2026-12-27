using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Diagnosis.Contracts;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

/// <summary>An Eligible diagnosis, a first one or a re-diagnosis, gives the student a Draft IEP, unless they have one: that one
/// stays as it is.</summary>
internal sealed class DraftIepHandler(IepDbContext db, DraftIepWrites drafts, TimeProvider clock)
    : IIntegrationEventHandler<EducationalDiagnosisApproved>
{
    /// <summary>The decorator saves, in the transaction that holds the lock.</summary>
    public async Task HandleAsync(EducationalDiagnosisApproved e, CancellationToken ct)
    {
        if (e.Outcome != DraftIepWrites.Eligible)
        {
            return;
        }

        await db.Database.LockAsync(IepLocks.Student, e.StudentId, ct);
        if (await db.Ieps.AnyAsync(
            i => i.StudentId == e.StudentId && (i.Status == IepStatus.Draft || i.EducationalDiagnosisId == e.EducationalDiagnosisId), ct))
        {
            return;
        }

        await drafts.AddAsync(e.EducationalDiagnosisId, e.ApprovedBy, clock.GetUtcNow(), ct);
    }
}

internal static class IepLocks
{
    /// <summary>Every change of the IEPs of a student takes it, before it reads what it decides on.</summary>
    public const string Student = "iep.student_ieps";
}
