using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using Catalog.Contracts.MedicalDiagnoses;
using Catalog.Contracts.Objectives;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

internal sealed class GetStudentDiagnosisPageHandler(
    DiagnosisDbContext db, DiagnosisAccess access, MedicalDiagnosisReads reads, StudentFactsReads facts, PeopleReads people)
    : IQueryHandler<GetStudentDiagnosisPageQuery, StudentDiagnosisPage>
{
    public async Task<Result<StudentDiagnosisPage>> HandleAsync(GetStudentDiagnosisPageQuery query, CancellationToken ct = default)
    {
        StudentAccess may = await access.ToStudentAsync(query.StudentId, ct);
        if (may == StudentAccess.None)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        List<MedicalDiagnosis> records = await db.MedicalDiagnoses.AsNoTracking().Where(d => d.StudentId == query.StudentId)
            .OrderByDescending(d => d.EnteredAt).ThenByDescending(d => d.Id).ToListAsync(ct);
        bool mayOpenFiles = await access.MayOpenFilesAsync(query.StudentId, ct);
        return new StudentDiagnosisPage(
            (await people.StudentsAsync([query.StudentId], ct))[query.StudentId], may == StudentAccess.Change,
            await access.MayAddAsync(query.StudentId, ct), mayOpenFiles, await facts.OfAsync(query.StudentId, ct),
            await reads.ItemsAsync(records, mayOpenFiles, ct));
    }
}

/// <summary>Adds a record. It counts at once: there is no "suspected" state and nobody verifies it.</summary>
internal sealed class AddMedicalDiagnosisHandler(
    DiagnosisDbContext db, DiagnosisAccess access, IMedicalDiagnosisDirectory catalog, MedicalDiagnosisReads reads, TimeProvider clock)
    : ICommandHandler<AddMedicalDiagnosisCommand, MedicalDiagnosisItem>
{
    public async Task<Result<MedicalDiagnosisItem>> HandleAsync(AddMedicalDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await access.ToStudentAsync(command.StudentId, ct) == StudentAccess.None)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (!await access.MayAddAsync(command.StudentId, ct))
        {
            return DiagnosisErrors.MedicalDiagnosisSupervisorOnly;
        }

        MedicalDiagnosisInput input = command.Input;
        if ((await catalog.KeepOfferedAsync([input.DiagnosisId!.Value], ct)).SingleOrDefault() is not { } offered)
        {
            return DiagnosisErrors.MedicalDiagnosisNotOffered;
        }

        MedicalSubtype? subtype = null;
        if (!string.IsNullOrWhiteSpace(input.SubtypeCode))
        {
            subtype = offered.Subtypes.SingleOrDefault(s => s.Code == input.SubtypeCode);
            if (subtype is null)
            {
                return DiagnosisErrors.SubtypeNotOfDiagnosis;
            }
        }

        var record = MedicalDiagnosis.Enter(
            command.StudentId, Picked(offered.Diagnosis), Picked(offered.Category),
            subtype is null ? null : new PickedSubtype(subtype.Code, subtype.NameAr, subtype.NameEn),
            new ReportDetails(
                Named<SeverityAsWritten>(input.Severity), input.ReportCode, input.DiagnosedOn, Named<DiagnosingBodyType>(input.BodyType), input.BodyName,
                input.ProfessionalName, input.ReportNumber, input.ReportDate, input.Recommendations, input.Notes),
            access.UserId, clock.GetUtcNow());
        db.MedicalDiagnoses.Add(record);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(record, ct);
    }

    /// <summary>The name was checked by the validator.</summary>
    private static TEnum? Named<TEnum>(string? name) where TEnum : struct, Enum => name is null ? null : Enum.Parse<TEnum>(name);

    private static PickedEntry Picked(EntryName entry) => new(entry.Id, entry.Code, entry.NameAr, entry.NameEn);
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

        switch (await access.ToStudentAsync(record.StudentId, ct))
        {
            case StudentAccess.None:
                return DiagnosisErrors.MedicalDiagnosisNotFound;
            case StudentAccess.Read:
                return DiagnosisErrors.MedicalDiagnosisSupervisorOnly;
        }

        // Before the version: it is marked once, so a client that knows an older one is told what happened.
        Result marked = record.MarkNoLongerApplies(access.UserId, clock.GetUtcNow());
        if (marked.IsFailure)
        {
            return marked.Error;
        }

        if (command.ExpectedVersion is { } expected && expected != record.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(record, ct);
    }
}
