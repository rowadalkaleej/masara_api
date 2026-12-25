using SharedKernel;

namespace Diagnosis.Domain.MedicalDiagnoses;

/// <summary>The only two states of a record. Stored by name.</summary>
internal enum MedicalDiagnosisState
{
    Current,
    NoLongerApplies,
}

/// <summary>The degree the outside report states, not the one the Supervisor approves. Stored by name.</summary>
internal enum SeverityAsWritten
{
    Mild,
    Moderate,
    Severe,
    Profound,
    NotStated,
}

/// <summary>Who made the diagnosis. Stored by name.</summary>
internal enum DiagnosingBodyType
{
    GovernmentHospital,
    PrivateHospitalOrClinic,
    DiagnosisCentre,
    MinistryAssessmentTeam,
    SchoolTeam,
    OutsideKingdom,
}

/// <summary>A catalog entry as it was named when the record was entered.</summary>
internal sealed record PickedEntry(Guid Id, string Code, string NameAr, string NameEn);

internal sealed record PickedSubtype(string Code, string NameAr, string NameEn);

/// <summary>What the outside report says, as entered. Every part is optional.</summary>
internal sealed record ReportDetails(
    SeverityAsWritten? Severity, string? ReportCode, DateOnly? DiagnosedOn, DiagnosingBodyType? BodyType, string? BodyName,
    string? ProfessionalName, string? ReportNumber, DateOnly? ReportDate, string? Recommendations, string? Notes);

/// <summary>
/// A condition an outside professional established, kept as evidence (glossary: Medical diagnosis, التشخيص الطبي). It is
/// never edited and never deleted: a new report is a new record, and the old one is marked No longer applies. Besides that
/// mark only what is expected of its report changes. The names stay as the catalog had them on entry. The audit log says who,
/// when and which student, and leaves out everything that tells the condition, because its readers may not read the diagnosis.
/// </summary>
internal sealed class MedicalDiagnosis : IAuditable
{
    public const int ReportCodeMaxLength = 100;
    public const int NameMaxLength = 200;
    public const int ReportNumberMaxLength = 100;
    public const int TextMaxLength = 4000;

    private MedicalDiagnosis()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }

    [AuditIgnore]
    public Guid DiagnosisId { get; private set; }

    [AuditIgnore]
    public string DiagnosisCode { get; private set; } = string.Empty;

    [AuditIgnore]
    public string DiagnosisNameAr { get; private set; } = string.Empty;

    [AuditIgnore]
    public string DiagnosisNameEn { get; private set; } = string.Empty;

    [AuditIgnore]
    public Guid CategoryId { get; private set; }

    [AuditIgnore]
    public string CategoryCode { get; private set; } = string.Empty;

    [AuditIgnore]
    public string CategoryNameAr { get; private set; } = string.Empty;

    [AuditIgnore]
    public string CategoryNameEn { get; private set; } = string.Empty;

    /// <summary>The three sub-type columns are filled together or not at all.</summary>
    [AuditIgnore]
    public string? SubtypeCode { get; private set; }

    [AuditIgnore]
    public string? SubtypeNameAr { get; private set; }

    [AuditIgnore]
    public string? SubtypeNameEn { get; private set; }

    [AuditIgnore]
    public SeverityAsWritten? Severity { get; private set; }

    /// <summary>The code as written on the report: free text, not checked against the catalog.</summary>
    [AuditIgnore]
    public string? ReportCode { get; private set; }
    public DateOnly? DiagnosedOn { get; private set; }
    public DiagnosingBodyType? BodyType { get; private set; }

    [AuditIgnore]
    public string? BodyName { get; private set; }

    [AuditIgnore]
    public string? ProfessionalName { get; private set; }

    [AuditIgnore]
    public string? ReportNumber { get; private set; }
    public DateOnly? ReportDate { get; private set; }

    [AuditIgnore]
    public string? Recommendations { get; private set; }

    [AuditIgnore]
    public string? Notes { get; private set; }
    public MedicalDiagnosisState State { get; private set; }
    public Guid EnteredBy { get; private set; }
    public DateTimeOffset EnteredAt { get; private set; }
    public Guid? NoLongerAppliesBy { get; private set; }
    public DateTimeOffset? NoLongerAppliesAt { get; private set; }

    /// <summary>The Supervisors are reminded on this date while the report is owed.</summary>
    public DateOnly? ReportExpectedOn { get; private set; }

    /// <summary>The report will never come, so the student's profile stops asking for it.</summary>
    public bool ReportNotRequired { get; private set; }
    public uint Version { get; private set; }

    public static MedicalDiagnosis Enter(
        Guid studentId, PickedEntry diagnosis, PickedEntry category, PickedSubtype? subtype, ReportDetails report, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        DiagnosisId = diagnosis.Id,
        DiagnosisCode = diagnosis.Code,
        DiagnosisNameAr = diagnosis.NameAr,
        DiagnosisNameEn = diagnosis.NameEn,
        CategoryId = category.Id,
        CategoryCode = category.Code,
        CategoryNameAr = category.NameAr,
        CategoryNameEn = category.NameEn,
        SubtypeCode = subtype?.Code,
        SubtypeNameAr = subtype?.NameAr,
        SubtypeNameEn = subtype?.NameEn,
        Severity = report.Severity,
        ReportCode = OptionalText.Clean(report.ReportCode),
        DiagnosedOn = report.DiagnosedOn,
        BodyType = report.BodyType,
        BodyName = OptionalText.Clean(report.BodyName),
        ProfessionalName = OptionalText.Clean(report.ProfessionalName),
        ReportNumber = OptionalText.Clean(report.ReportNumber),
        ReportDate = report.ReportDate,
        Recommendations = OptionalText.Clean(report.Recommendations),
        Notes = OptionalText.Clean(report.Notes),
        State = MedicalDiagnosisState.Current,
        EnteredBy = by,
        EnteredAt = now,
    };

    /// <summary>Replaces what was expected before; no date and "required" is where a record starts.</summary>
    public void ExpectReport(DateOnly? on, bool notRequired)
    {
        ReportExpectedOn = on;
        ReportNotRequired = notRequired;
    }

    /// <summary>Once: a later report replaced or withdrew the record.</summary>
    public Result MarkNoLongerApplies(Guid by, DateTimeOffset now)
    {
        if (State == MedicalDiagnosisState.NoLongerApplies)
        {
            return DiagnosisErrors.AlreadyNoLongerApplies;
        }

        State = MedicalDiagnosisState.NoLongerApplies;
        NoLongerAppliesBy = by;
        NoLongerAppliesAt = now;
        return Result.Success();
    }
}

internal static class OptionalText
{
    /// <summary>Trimmed; a blank text is no text.</summary>
    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
