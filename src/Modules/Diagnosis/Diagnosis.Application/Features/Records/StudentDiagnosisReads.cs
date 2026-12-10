using Diagnosis.Contracts.Records;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Domain.Records;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Records;

/// <summary>Maps student diagnoses and checks their details against the diagnosis definition (plan A5, R5).</summary>
internal sealed class StudentDiagnosisReads(DiagnosisDbContext db)
{
    public static readonly string[] SourceTypes =
        ["GovernmentHospital", "PrivateHospitalOrClinic", "DiagnosisCentre", "MinistryTeam", "SchoolTeam", "Abroad"];

    private static readonly string[] SideValues = ["Right", "Left"];

    public Task<StudentDiagnosis?> FindAsync(Guid studentId, Guid id, CancellationToken ct) =>
        db.StudentDiagnoses.Include(s => s.History).Include(s => s.Attachments).SingleOrDefaultAsync(s => s.Id == id && s.StudentId == studentId, ct);

    public async Task<IReadOnlyList<StudentDiagnosisItem>> MapAsync(IReadOnlyList<StudentDiagnosis> records, bool limited, CancellationToken ct)
    {
        Guid[] ids = [.. records.Select(r => r.DiagnosisId).Distinct()];
        Dictionary<Guid, DiagnosisDefinition> definitions = await db.Diagnoses.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        Dictionary<Guid, DiagnosisCategory> categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        return [.. records.Select(r => Map(r, definitions[r.DiagnosisId], categories[definitions[r.DiagnosisId].CategoryId], limited))];
    }

    private static StudentDiagnosisItem Map(StudentDiagnosis r, DiagnosisDefinition d, DiagnosisCategory c, bool limited)
    {
        List<SeverityValueDto> severities = [.. r.Severities.Select(s => new SeverityValueDto(s.ScaleId, s.Value, s.Side))];
        // Q3: the severity is a number; its band (e.g. "mild") is shown as a hint next to it.
        List<(SeverityScale? Scale, SeverityValue Value)> rated = [.. r.Severities.Select(s => (d.Scales.FirstOrDefault(x => x.Id == s.ScaleId), s))];
        List<string> labelsAr = [.. rated.Select(x => Label(x.Scale, x.Value, ar: true))];
        List<string> labelsEn = [.. rated.Select(x => Label(x.Scale, x.Value, ar: false))];
        StudentDiagnosisInput? details = limited ? null : new StudentDiagnosisInput(
            r.DiagnosisId, r.ClassificationSystem, r.ClassificationCode, r.DiagnosedOn, r.SourceType, r.SourceName, r.SourceCity, r.ProfessionalName,
            r.ProfessionalSpecialization, r.ProfessionalLicence, r.ReportNumber, r.ReportDate, r.ReportLanguage, r.Recommendations, r.ReevaluateOn,
            r.ReportValidUntil, r.Notes, r.SubtypeIds, severities,
            [.. r.Values.Select(v => new FieldValueDto(v.FieldId, v.Side, v.Number, v.Text, v.Date, v.Bool, v.OptionIds))],
            [.. r.Tests.Select(t => new TestResultDto(t.Instrument, t.Date, t.Assessor, t.Result, t.InstrumentId))], r.PartOfIds, r.CausedById);
        return new StudentDiagnosisItem(
            r.Id, r.StudentId, d.Id, d.Code, d.NameAr, d.NameEn, c.NameAr, c.NameEn, r.Status.ToString(), r.IsPrimary, limited, severities,
            labelsAr, labelsEn, details,
            limited ? [] : [.. r.Attachments.OrderBy(a => a.UploadedAt).Select(a => new AttachmentItem(a.Id, a.Kind, a.FileName, a.ContentType, a.SizeBytes, a.UploadedAt, a.UploadedBy))],
            limited ? [] : [.. r.History.OrderBy(h => h.ChangedAt).Select(h => new StatusChangeItem(h.From?.ToString(), h.To.ToString(), h.Reason, h.ChangedAt, h.ChangedBy))],
            r.VerifiedAt, r.VerifiedBy, r.ReplacesId, r.CreatedAt, r.CreatedBy, r.Version);
    }

    /// <summary>"2 / 3 (moderate)": the value out of the scale's top number, with its band hint.</summary>
    private static string Label(SeverityScale? scale, SeverityValue v, bool ar)
    {
        if (scale is null)
        {
            return v.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        string text = $"{v.Value} / {scale.MaxValue}";
        return scale.BandOf(v.Value) is { } band ? $"{text} ({(ar ? band.NameAr : band.NameEn)})" : text;
    }

    /// <summary>Checks the details against the definition (sub-types, severity, report fields, links); returns the
    /// domain values, or an error.</summary>
    public async Task<Result<Details>> CheckAsync(StudentDiagnosisInput input, DiagnosisDefinition d, Guid studentId, Guid? self, CancellationToken ct)
    {
        if (input.SourceType is { } source && !SourceTypes.Contains(source) || input.ReportDate is { } rd && input.DiagnosedOn is { } dd && rd < dd.AddYears(-50))
        {
            return DiagnosisErrors.RecordInvalid;
        }

        List<Guid> subtypes = [.. (input.SubtypeIds ?? []).Distinct()];
        List<DiagnosisSubtype> chosen = [.. d.Subtypes.Where(s => subtypes.Contains(s.Id))];
        if (chosen.Count != subtypes.Count || chosen.Where(s => s.Group is not null && !s.Multiple).GroupBy(s => s.Group).Any(g => g.Count() > 1))
        {
            return DiagnosisErrors.RecordInvalid;
        }

        List<SeverityValue> severities = [];
        foreach (SeverityValueDto s in input.Severities ?? [])
        {
            SeverityScale? scale = d.Scales.FirstOrDefault(x => x.Id == s.ScaleId);
            if (scale is null || s.Value < scale.MinValue || s.Value > scale.MaxValue || !SideFits(scale.PerSide, s.Side))
            {
                return DiagnosisErrors.RecordInvalid;
            }

            severities.Add(new SeverityValue(s.ScaleId, s.Value, scale.PerSide is null ? null : s.Side));
        }

        if (severities.GroupBy(s => (s.ScaleId, s.Side)).Any(g => g.Count() > 1))
        {
            return DiagnosisErrors.RecordInvalid;
        }

        List<FieldValue> values = [];
        foreach (FieldValueDto v in input.Values ?? [])
        {
            ReportField? field = d.Fields.FirstOrDefault(f => f.Id == v.FieldId);
            if (field is null || !SideFits(field.PerSide, v.Side) || !ValueFits(field, v))
            {
                return DiagnosisErrors.RecordInvalid;
            }

            values.Add(new FieldValue(v.FieldId, field.PerSide is null ? null : v.Side, v.Number, v.Text?.Trim(), v.Date, v.Bool, v.OptionIds?.Distinct().ToList()));
        }

        if (values.GroupBy(v => (v.FieldId, v.Side)).Any(g => g.Count() > 1))
        {
            return DiagnosisErrors.RecordInvalid;
        }

        List<TestResult> tests = [];
        foreach (TestResultDto t in input.Tests ?? [])
        {
            if (string.IsNullOrWhiteSpace(t.Instrument) || t.Instrument.Length > 200 || (t.Result?.Length ?? 0) > 500 || (t.Assessor?.Length ?? 0) > 200)
            {
                return DiagnosisErrors.RecordInvalid;
            }

            tests.Add(new TestResult(t.Instrument.Trim(), t.InstrumentId, t.Date, t.Assessor?.Trim(), t.Result?.Trim()));
        }

        List<Guid> links = [.. (input.PartOfIds ?? []).Distinct()];
        if (input.CausedById is { } cause)
        {
            links.Add(cause);
        }

        if (links.Contains(self ?? Guid.Empty) || links.Count > 0
            && await db.StudentDiagnoses.CountAsync(s => s.StudentId == studentId && links.Contains(s.Id), ct) != links.Distinct().Count())
        {
            return DiagnosisErrors.RecordInvalid;
        }

        if (input.PartOfIds is { Count: > 0 } && !d.IsComposite)
        {
            return DiagnosisErrors.RecordInvalid;
        }

        DiagnosisReport report = new(
            input.ClassificationSystem, input.ClassificationCode, input.DiagnosedOn, input.SourceType, input.SourceName, input.SourceCity, input.ProfessionalName,
            input.ProfessionalSpecialization, input.ProfessionalLicence, input.ReportNumber, input.ReportDate, input.ReportLanguage, input.Recommendations,
            input.ReevaluateOn, input.ReportValidUntil, input.Notes);
        if (TooLong(report))
        {
            return DiagnosisErrors.RecordInvalid;
        }

        return new Details(report, subtypes, severities, values, tests, [.. (input.PartOfIds ?? []).Distinct()], input.CausedById);
    }

    /// <summary>What confirming needs (DX6): the date, the required severity scales and report fields (both sides when
    /// per side), a report file, and two parts for a composite diagnosis.</summary>
    public static bool CanConfirm(StudentDiagnosis r, DiagnosisDefinition d)
    {
        static bool sides(string? perSide, Func<string?, bool> has) => perSide is null ? has(null) : has("Right") && has("Left");
        return r.DiagnosedOn is not null
            && d.Scales.Where(s => s.Required && s.IsActive).All(s => sides(s.PerSide, side => r.Severities.Any(v => v.ScaleId == s.Id && v.Side == side)))
            && d.Fields.Where(f => f.Required && f.IsActive).All(f => sides(f.PerSide, side => r.Values.Any(v => v.FieldId == f.Id && v.Side == side)))
            && r.Attachments.Any(a => a.Kind == "Report")
            && (!d.IsComposite || r.PartOfIds.Count >= 2);
    }

    private static bool SideFits(string? perSide, string? side) => perSide is null ? side is null : side is not null && SideValues.Contains(side);

    private static bool ValueFits(ReportField f, FieldValueDto v) => f.Kind switch
    {
        ReportFieldKind.Number => v.Number is { } n && (f.Min is not { } min || n >= min) && (f.Max is not { } max || n <= max),
        ReportFieldKind.Text => !string.IsNullOrWhiteSpace(v.Text) && v.Text.Length <= 1000,
        ReportFieldKind.Date => v.Date is not null,
        ReportFieldKind.YesNo => v.Bool is not null,
        ReportFieldKind.Choice => v.OptionIds is { Count: 1 } one && f.Options.Any(o => o.Id == one[0]),
        ReportFieldKind.MultiChoice => v.OptionIds is { Count: > 0 } many && many.All(id => f.Options.Any(o => o.Id == id)),
        _ => false,
    };

    private static bool TooLong(DiagnosisReport r) =>
        (r.ClassificationSystem?.Length ?? 0) > 20 || (r.ClassificationCode?.Length ?? 0) > 30 || (r.SourceName?.Length ?? 0) > 200
        || (r.SourceCity?.Length ?? 0) > 100 || (r.ProfessionalName?.Length ?? 0) > 200 || (r.ProfessionalSpecialization?.Length ?? 0) > 200
        || (r.ProfessionalLicence?.Length ?? 0) > 50 || (r.ReportNumber?.Length ?? 0) > 50 || (r.ReportLanguage?.Length ?? 0) > 20
        || (r.Recommendations?.Length ?? 0) > 4000 || (r.Notes?.Length ?? 0) > 4000;
}

internal sealed record Details(
    DiagnosisReport Report, IReadOnlyList<Guid> SubtypeIds, IReadOnlyList<SeverityValue> Severities, IReadOnlyList<FieldValue> Values,
    IReadOnlyList<TestResult> Tests, IReadOnlyList<Guid> PartOfIds, Guid? CausedById);
