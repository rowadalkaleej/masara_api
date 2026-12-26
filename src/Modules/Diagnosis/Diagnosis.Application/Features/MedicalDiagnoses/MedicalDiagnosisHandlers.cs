using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Catalog.Contracts.MedicalDiagnoses;
using Diagnosis.Application.Features.EducationalDiagnoses;
using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

internal sealed class GetStudentDiagnosisPageHandler(
    DiagnosisDbContext db, DiagnosisAccess access, MedicalDiagnosisReads reads, StudentFactsReads facts, PeopleReads people,
    ReDiagnosisReads reDiagnoses)
    : IQueryHandler<GetStudentDiagnosisPageQuery, StudentDiagnosisPage>
{
    public async Task<Result<StudentDiagnosisPage>> HandleAsync(GetStudentDiagnosisPageQuery query, CancellationToken ct = default)
    {
        MedicalRights may = await access.ToMedicalDiagnosesAsync(query.StudentId, ct);
        if (may.Access == StudentAccess.None)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        List<MedicalDiagnosis> records = await db.MedicalDiagnoses.AsNoTracking().Where(d => d.StudentId == query.StudentId)
            .OrderByDescending(d => d.EnteredAt).ThenByDescending(d => d.Id).ToListAsync(ct);
        CurrentDiagnosis? current = await db.LatestApprovedDiagnoses.Where(d => d.StudentId == query.StudentId)
            .Select(d => new CurrentDiagnosis(
                new CatalogName(d.CategoryId!.Value, d.CategoryCode!, d.CategoryNameAr!, d.CategoryNameEn!), d.Degree, d.Id, d.ApprovedAt!.Value))
            .SingleOrDefaultAsync(ct);
        return new StudentDiagnosisPage(
            (await people.StudentsAsync([query.StudentId], ct))[query.StudentId], may.Access == StudentAccess.Change, may.MayAdd, may.MayOpenFiles,
            may.Access == StudentAccess.Change, await facts.OfAsync(query.StudentId, ct), await reads.ItemsAsync(records, may.MayOpenFiles, ct),
            current, current is null ? null : await reDiagnoses.OfStudentAsync(query.StudentId, may.Access, ct),
            CanHide: may.Access == StudentAccess.Change);
    }
}

/// <summary>Adds a record. It counts at once: there is no "suspected" state and nobody verifies it.</summary>
internal sealed class AddMedicalDiagnosisHandler(
    DiagnosisDbContext db, DiagnosisAccess access, IMedicalDiagnosisDirectory catalog, MedicalDiagnosisReads reads, TimeProvider clock)
    : ICommandHandler<AddMedicalDiagnosisCommand, MedicalDiagnosisItem>
{
    public async Task<Result<MedicalDiagnosisItem>> HandleAsync(AddMedicalDiagnosisCommand command, CancellationToken ct = default)
    {
        MedicalRights may = await access.ToMedicalDiagnosesAsync(command.StudentId, ct);
        if (may.Access == StudentAccess.None)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (!may.MayAdd)
        {
            return DiagnosisErrors.MedicalDiagnosisSupervisorOnly;
        }

        Result<MedicalDiagnosis> entered = await catalog.EnterAsync(command.StudentId, command.Input, access.UserId, clock.GetUtcNow(), ct);
        if (entered.IsFailure)
        {
            return entered.Error;
        }

        await db.AddRecordAsync(entered.Value!, ct);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(entered.Value!, may.MayOpenFiles, ct);
    }
}

internal sealed class MarkNoLongerAppliesHandler(DiagnosisDbContext db, DiagnosisAccess access, MedicalDiagnosisReads reads, TimeProvider clock)
    : ICommandHandler<MarkNoLongerAppliesCommand, MedicalDiagnosisItem>
{
    public async Task<Result<MedicalDiagnosisItem>> HandleAsync(MarkNoLongerAppliesCommand command, CancellationToken ct = default)
    {
        if (await db.MedicalDiagnoses.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } record)
        {
            return DiagnosisErrors.MedicalDiagnosisNotFound;
        }

        if (await access.RefusalAsync(record.StudentId, DiagnosisErrors.MedicalDiagnosisNotFound, DiagnosisErrors.MedicalDiagnosisSupervisorOnly, ct)
            is { } refusal)
        {
            return refusal;
        }

        // Before the version: it is marked once, so a client that knows an older one is told what happened.
        DateTimeOffset now = clock.GetUtcNow();
        Result marked = record.MarkNoLongerApplies(access.UserId, now);
        if (marked.IsFailure)
        {
            return marked.Error;
        }

        if (command.ExpectedVersion is { } expected && expected != record.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        await db.RenewOpenDiagnosisAsync(record.StudentId, ct);
        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, record.StudentId));
        await db.SaveChangesAsync(ct);
        return await reads.ItemForSupervisorAsync(record, ct);
    }
}
