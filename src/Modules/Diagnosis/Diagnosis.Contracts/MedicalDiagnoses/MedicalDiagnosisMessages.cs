using BuildingBlocks.Messaging;
using Diagnosis.Contracts.EducationalDiagnoses;

namespace Diagnosis.Contracts.MedicalDiagnoses;

/// <summary>A catalog entry as it was named when the record was entered.</summary>
public sealed record CatalogName(Guid Id, string Code, string NameAr, string NameEn);

public sealed record SubtypeName(string Code, string NameAr, string NameEn);

/// <summary>A medical diagnosis of a student. <see cref="Severity"/> is the severity as written on the report: <c>Mild</c>,
/// <c>Moderate</c>, <c>Severe</c>, <c>Profound</c>, <c>NotStated</c> or null. <see cref="BodyType"/>:
/// <c>GovernmentHospital</c>, <c>PrivateHospitalOrClinic</c>, <c>DiagnosisCentre</c>, <c>MinistryAssessmentTeam</c>,
/// <c>SchoolTeam</c>, <c>OutsideKingdom</c> or null. <see cref="State"/>: <c>Current</c> or <c>NoLongerApplies</c>.
/// <see cref="Report"/>, a mark beside the state: <c>Missing</c>, <c>NotRequired</c> or <c>OnFile</c>, which means that a file
/// of kind <c>Report</c> is attached. <see cref="ReportExpectedOn"/>: null when no date is set, and once the report is on
/// file. <see cref="Files"/>: the oldest first, null when the caller may not list them. <see cref="IsHiddenFromGuardian"/> hides
/// its files too, whatever they say themselves.</summary>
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
    string Report,
    DateOnly? ReportExpectedOn,
    IReadOnlyList<MedicalFileItem>? Files,
    bool IsHiddenFromGuardian,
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

/// <summary>The category and degree the school goes by: those of the latest approved educational diagnosis.</summary>
public sealed record CurrentDiagnosis(CatalogName Category, string? Degree, Guid EducationalDiagnosisId, DateTimeOffset ApprovedAt);

/// <summary>The student's diagnosis page. The records are in the order they were entered, the newest first.
/// <see cref="CanEdit"/>: whether the caller may change what is there: the facts, "no longer applies" and what is expected of a
/// report (Supervisors). <see cref="CanAdd"/>: whether they may add a medical diagnosis and attach files (Supervisors, and the
/// specialists on the care team). <see cref="CanOpenFiles"/>: whether they may list and open the files.
/// <see cref="CanAcceptUploads"/>: whether they may see and accept what the guardians sent (Supervisors).
/// <see cref="CanHide"/>: whether they may hide a record or a file from the guardian (Supervisors).
/// <see cref="Current"/>: null until an educational diagnosis is approved; a medical diagnosis never sets it.
/// <see cref="ReDiagnosis"/>: null as long.</summary>
public sealed record StudentDiagnosisPage(
    DiagnosisStudent Student, bool CanEdit, bool CanAdd, bool CanOpenFiles, bool CanAcceptUploads, StudentFactsItem Facts,
    IReadOnlyList<MedicalDiagnosisItem> MedicalDiagnoses, CurrentDiagnosis? Current, ReDiagnosisPlan? ReDiagnosis, bool CanHide);

/// <summary>What is kept once for the student. <see cref="Version"/> is the <c>If-Match</c> token, null while nothing was
/// saved.</summary>
public sealed record StudentFactsItem(
    string? NoorCategory, string? DisabilityCardNumber, DateOnly? DisabilityCardExpiry, DiagnosisActor? UpdatedBy, DateTimeOffset? UpdatedAt, uint? Version);

public sealed record GetStudentDiagnosisPageQuery(Guid StudentId) : IQuery<StudentDiagnosisPage>;

public sealed record AddMedicalDiagnosisCommand(Guid StudentId, MedicalDiagnosisInput Input) : ICommand<MedicalDiagnosisItem>;

public sealed record MarkNoLongerAppliesCommand(Guid Id, uint? ExpectedVersion) : ICommand<MedicalDiagnosisItem>;

/// <summary>What is expected of the report: a date from today on, or that it is not required, or neither. Not both.</summary>
public sealed record SetReportExpectationCommand(
    Guid MedicalDiagnosisId, DateOnly? ExpectedOn, bool? NotRequired, uint? ExpectedVersion) : ICommand<MedicalDiagnosisItem>;

/// <summary>The mark on the student's profile. <see cref="MedicalReportMissing"/>: the student has no current medical
/// diagnosis, or has one whose report is missing.</summary>
public sealed record ReportMark(bool MedicalReportMissing);

public sealed record GetReportMarkQuery(Guid StudentId) : IQuery<ReportMark>;

/// <summary>Replaces all three facts. <see cref="ExpectedVersion"/> is null only for the first save.</summary>
public sealed record SaveStudentFactsCommand(
    Guid StudentId, string? NoorCategory, string? DisabilityCardNumber, DateOnly? DisabilityCardExpiry, uint? ExpectedVersion) : ICommand<StudentFactsItem>;
