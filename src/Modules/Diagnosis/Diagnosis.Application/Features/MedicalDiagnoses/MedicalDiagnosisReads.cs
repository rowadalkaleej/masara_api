using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

/// <summary>Medical diagnoses as the API shows them.</summary>
internal sealed class MedicalDiagnosisReads(PeopleReads people)
{
    public async Task<MedicalDiagnosisItem> ItemAsync(MedicalDiagnosis record, CancellationToken ct) => (await ItemsAsync([record], ct))[0];

    public async Task<IReadOnlyList<MedicalDiagnosisItem>> ItemsAsync(IReadOnlyList<MedicalDiagnosis> records, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, DiagnosisActor> actors =
            await people.ActorsAsync(records.SelectMany(r => new Guid?[] { r.EnteredBy, r.NoLongerAppliesBy }), ct);
        return [.. records.Select(r => new MedicalDiagnosisItem(
            r.Id,
            new CatalogName(r.DiagnosisId, r.DiagnosisCode, r.DiagnosisNameAr, r.DiagnosisNameEn),
            new CatalogName(r.CategoryId, r.CategoryCode, r.CategoryNameAr, r.CategoryNameEn),
            r.SubtypeCode is { } code ? new SubtypeName(code, r.SubtypeNameAr!, r.SubtypeNameEn!) : null,
            r.Severity?.ToString(), r.ReportCode, r.DiagnosedOn, r.BodyType?.ToString(), r.BodyName, r.ProfessionalName, r.ReportNumber, r.ReportDate,
            r.Recommendations, r.Notes, r.State.ToString(), actors[r.EnteredBy], r.EnteredAt,
            r.NoLongerAppliesBy is { } by ? actors[by] : null, r.NoLongerAppliesAt, r.Version))];
    }
}
