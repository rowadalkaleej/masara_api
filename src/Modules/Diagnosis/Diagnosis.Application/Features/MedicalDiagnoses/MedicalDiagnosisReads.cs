using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

/// <summary>Medical diagnoses as the API shows them.</summary>
internal sealed class MedicalDiagnosisReads(DiagnosisDbContext db, PeopleReads people)
{
    public async Task<MedicalDiagnosisItem> ItemAsync(MedicalDiagnosis record, bool mayOpenFiles, CancellationToken ct) =>
        (await ItemsAsync([record], mayOpenFiles, ct))[0];

    /// <summary>As shown to a Supervisor after a change; they open the files.</summary>
    public Task<MedicalDiagnosisItem> ItemForSupervisorAsync(MedicalDiagnosis record, CancellationToken ct) => ItemAsync(record, mayOpenFiles: true, ct);

    /// <summary>The records, with their files only when the caller may open those.</summary>
    public async Task<IReadOnlyList<MedicalDiagnosisItem>> ItemsAsync(IReadOnlyList<MedicalDiagnosis> records, bool mayOpenFiles, CancellationToken ct)
    {
        Guid[] ids = [.. records.Select(r => r.Id)];
        IQueryable<MedicalFile> ofRecords = db.MedicalFiles.AsNoTracking().Where(f => ids.Contains(f.MedicalDiagnosisId));
        List<MedicalFile> attached = mayOpenFiles ? await ofRecords.OrderBy(f => f.AttachedAt).ThenBy(f => f.Id).ToListAsync(ct) : [];
        HashSet<Guid> withReport = mayOpenFiles
            ? [.. attached.Where(f => f.Kind == MedicalFileKind.Report).Select(f => f.MedicalDiagnosisId)]
            : [.. await ofRecords.Where(f => f.Kind == MedicalFileKind.Report).Select(f => f.MedicalDiagnosisId).Distinct().ToListAsync(ct)];
        ILookup<Guid, MedicalFile> files = attached.ToLookup(f => f.MedicalDiagnosisId);
        Guid[] fileIds = [.. attached.Select(f => f.Id)];
        Dictionary<Guid, GuardianUpload> uploads = fileIds.Length == 0 ? [] : await db.GuardianUploads.AsNoTracking()
            .Where(u => u.MedicalFileId != null && fileIds.Contains(u.MedicalFileId.Value)).ToDictionaryAsync(u => u.MedicalFileId!.Value, ct);
        IReadOnlySet<Guid> hidden = await db.HiddenAsync([.. ids, .. fileIds], ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(
            [
                .. records.SelectMany(r => new Guid?[] { r.EnteredBy, r.NoLongerAppliesBy }), .. attached.Select(f => (Guid?)f.AttachedBy),
                .. uploads.Values.SelectMany(u => new[] { u.UploadedBy, u.AcceptedBy }),
            ], ct);
        return [.. records.Select(r => new MedicalDiagnosisItem(
            r.Id,
            new CatalogName(r.DiagnosisId, r.DiagnosisCode, r.DiagnosisNameAr, r.DiagnosisNameEn),
            new CatalogName(r.CategoryId, r.CategoryCode, r.CategoryNameAr, r.CategoryNameEn),
            r.SubtypeCode is { } code ? new SubtypeName(code, r.SubtypeNameAr!, r.SubtypeNameEn!) : null,
            r.Severity?.ToString(), r.ReportCode, r.DiagnosedOn, r.BodyType?.ToString(), r.BodyName, r.ProfessionalName, r.ReportNumber, r.ReportDate,
            r.Recommendations, r.Notes, r.State.ToString(), actors[r.EnteredBy], r.EnteredAt,
            r.NoLongerAppliesBy is { } by ? actors[by] : null, r.NoLongerAppliesAt,
            withReport.Contains(r.Id) ? "OnFile" : r.ReportNotRequired ? "NotRequired" : "Missing", withReport.Contains(r.Id) ? null : r.ReportExpectedOn,
            mayOpenFiles
                ? [.. files[r.Id].Select(f => new MedicalFileItem(
                    f.Id, f.Kind.ToString(), f.FileName, f.ContentType, f.SizeBytes, actors[f.AttachedBy], f.AttachedAt,
                    uploads.TryGetValue(f.Id, out GuardianUpload? u)
                        ? new AcceptedGuardianUpload(actors.GetValueOrDefault(u.UploadedBy), u.UploadedAt, actors[u.AcceptedBy!.Value], u.AcceptedAt!.Value) : null,
                    hidden.Contains(f.Id)))]
                : null,
            hidden.Contains(r.Id), r.Version))];
    }
}
