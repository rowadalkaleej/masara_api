using BuildingBlocks.Outbox;
using Catalog.Contracts.MedicalDiagnoses;
using Catalog.Contracts.Objectives;
using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

internal static class MedicalDiagnosisEntry
{
    /// <summary>The new record of what <see cref="MedicalDiagnosisInputRules"/> let through, with the names the catalog has
    /// now. The caller adds and saves it.</summary>
    public static async Task<Result<MedicalDiagnosis>> EnterAsync(
        this IMedicalDiagnosisDirectory catalog, Guid studentId, MedicalDiagnosisInput input, Guid by, DateTimeOffset now, CancellationToken ct)
    {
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

        return MedicalDiagnosis.Enter(
            studentId, Picked(offered.Diagnosis), Picked(offered.Category),
            subtype is null ? null : new PickedSubtype(subtype.Code, subtype.NameAr, subtype.NameEn),
            new ReportDetails(
                Named<SeverityAsWritten>(input.Severity), input.ReportCode, input.DiagnosedOn, Named<DiagnosingBodyType>(input.BodyType), input.BodyName,
                input.ProfessionalName, input.ReportNumber, input.ReportDate, input.Recommendations, input.Notes),
            by, now);
    }

    /// <summary>Adds the new record. An open educational diagnosis shows by itself what the record brings, and gets a new version, so
    /// that nobody approves it from a review without the record. When it is approved already, the Supervisors are told. The caller
    /// saves.</summary>
    public static async Task AddRecordAsync(this DiagnosisDbContext db, MedicalDiagnosis record, CancellationToken ct)
    {
        db.MedicalDiagnoses.Add(record);

        if (!await db.RenewOpenDiagnosisAsync(record.StudentId, ct)
            && await db.LatestApprovedDiagnoses.Where(d => d.StudentId == record.StudentId).Select(d => (Guid?)d.Id).SingleOrDefaultAsync(ct) is { } approved)
        {
            db.Outbox().Enqueue(new MedicalDiagnosisAddedAfterApproval(
                Guid.CreateVersion7(), record.EnteredAt, approved, record.StudentId, record.EnteredBy));
        }
    }

    /// <summary>Gives the open educational diagnosis of the student a new version, because its review shows the Current records.
    /// False when there is none. This locks the row as well: it waits for an approval that is under way, and does not count the
    /// diagnosis after it.</summary>
    public static async Task<bool> RenewOpenDiagnosisAsync(this DiagnosisDbContext db, Guid studentId, CancellationToken ct) =>
        await db.OpenEducationalDiagnoses.Where(d => d.StudentId == studentId)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.StudentId, d => d.StudentId), ct) > 0;

    /// <summary>The name was checked by the validator.</summary>
    private static TEnum? Named<TEnum>(string? name) where TEnum : struct, Enum => name is null ? null : Enum.Parse<TEnum>(name);

    private static PickedEntry Picked(EntryName entry) => new(entry.Id, entry.Code, entry.NameAr, entry.NameEn);
}
