using BuildingBlocks.Messaging;

namespace Diagnosis.Contracts.MedicalDiagnoses;

/// <summary>A catalog entry as it was named when the record was entered.</summary>
public sealed record CatalogName(Guid Id, string Code, string NameAr, string NameEn);

public sealed record SubtypeName(string Code, string NameAr, string NameEn);

/// <summary>A medical diagnosis of a student. <see cref="Severity"/> is the severity as written on the report: <c>Mild</c>,
/// <c>Moderate</c>, <c>Severe</c>, <c>Profound</c>, <c>NotStated</c> or null. <see cref="BodyType"/>:
/// <c>GovernmentHospital</c>, <c>PrivateHospitalOrClinic</c>, <c>DiagnosisCentre</c>, <c>MinistryAssessmentTeam</c>,
/// <c>SchoolTeam</c>, <c>OutsideKingdom</c> or null. <see cref="State"/>: <c>Current</c> or <c>NoLongerApplies</c>.</summary>
public sealed record MedicalDiagnosisItem(
    Guid Id,
    CatalogName Diagnosis,
    CatalogName Category,
    SubtypeName? Subtype,
    string? Severity,
    string? ReportCode,
    DateOnly? DiagnosedOn,
    string? BodyType,
    string? BodyName,
    string? ProfessionalName,
    string? ReportNumber,
    DateOnly? ReportDate,
    string? Recommendations,
    string? Notes,
    string State,
    DiagnosisActor EnteredBy,
    DateTimeOffset EnteredAt,
    DiagnosisActor? NoLongerAppliesBy,
    DateTimeOffset? NoLongerAppliesAt,
    uint Version);

/// <summary>Only <see cref="DiagnosisId"/> is required. The category comes from the catalog.</summary>
public sealed record MedicalDiagnosisInput(
    Guid? DiagnosisId,
    string? SubtypeCode,
    string? Severity,
    string? ReportCode,
    DateOnly? DiagnosedOn,
    string? BodyType,
    string? BodyName,
    string? ProfessionalName,
    string? ReportNumber,
    DateOnly? ReportDate,
    string? Recommendations,
    string? Notes);

/// <summary>The student's diagnosis page. The records are in the order they were entered, the newest first.
/// <see cref="CanEdit"/>: whether the caller may change what is there (Supervisors). <see cref="CanAdd"/>: whether they may
/// add a medical diagnosis (Supervisors, and the specialists on the care team).</summary>
public sealed record StudentDiagnosisPage(
    DiagnosisStudent Student, bool CanEdit, bool CanAdd, StudentFactsItem Facts, IReadOnlyList<MedicalDiagnosisItem> MedicalDiagnoses);

/// <summary>What is kept once for the student. <see cref="Version"/> is the <c>If-Match</c> token, null while nothing was
/// saved.</summary>
public sealed record StudentFactsItem(
    string? NoorCategory, string? DisabilityCardNumber, DateOnly? DisabilityCardExpiry, DiagnosisActor? UpdatedBy, DateTimeOffset? UpdatedAt, uint? Version);

public sealed record GetStudentDiagnosisPageQuery(Guid StudentId) : IQuery<StudentDiagnosisPage>;

public sealed record AddMedicalDiagnosisCommand(Guid StudentId, MedicalDiagnosisInput Input) : ICommand<MedicalDiagnosisItem>;

public sealed record MarkNoLongerAppliesCommand(Guid Id, uint? ExpectedVersion) : ICommand<MedicalDiagnosisItem>;

/// <summary>Replaces all three facts. <see cref="ExpectedVersion"/> is null only for the first save.</summary>
public sealed record SaveStudentFactsCommand(
    Guid StudentId, string? NoorCategory, string? DisabilityCardNumber, DateOnly? DisabilityCardExpiry, uint? ExpectedVersion) : ICommand<StudentFactsItem>;
