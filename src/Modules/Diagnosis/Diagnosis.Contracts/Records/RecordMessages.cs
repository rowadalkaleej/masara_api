using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;

namespace Diagnosis.Contracts.Records;

// Diagnosis plan A4 (care team) and A5 (student diagnoses). Messages by student id are checked against the student's
// branch and the caller's assignment in the handler (404 outside it), as in the Students module.

// ---------------------------------------------------------------- care team (R10)

public sealed record CareTeamMemberItem(
    Guid Id, Guid StudentId, Guid AcademicYearId, Guid UserId, string? UserName, string? UserEmail, Guid DisciplineId, string DisciplineCode,
    string DisciplineNameAr, string DisciplineNameEn, Guid? SubjectId, string? Role, DateTimeOffset CreatedAt);

public sealed record CareTeamMemberInput(Guid UserId, Guid DisciplineId, Guid? SubjectId = null, string? Role = null, Guid? AcademicYearId = null);

public sealed record ListCareTeamQuery(Guid StudentId, Guid? AcademicYearId) : IQuery<IReadOnlyList<CareTeamMemberItem>>;

public sealed record AddCareTeamMemberCommand(Guid StudentId, CareTeamMemberInput Input) : ICommand<CareTeamMemberItem>;

public sealed record RemoveCareTeamMemberCommand(Guid StudentId, Guid MemberId) : ICommand;

/// <summary>Adds the teachers of the student's group this term as subject teachers (R10).</summary>
public sealed record FillCareTeamFromTeachingCommand(Guid StudentId) : ICommand<IReadOnlyList<CareTeamMemberItem>>;

/// <summary>Staff of the branch that may be put on a care team (users holding any role in it).</summary>
public sealed record CareTeamCandidate(Guid UserId, string Name, string? Email);

public sealed record SearchCareTeamCandidatesQuery(Guid StudentId, string? Search) : IQuery<IReadOnlyList<CareTeamCandidate>>;

// ---------------------------------------------------------------- student diagnoses (A5)

/// <summary>A severity (Q3): a number within the scale's range; <see cref="Side"/> for per-ear or per-eye scales.</summary>
public sealed record SeverityValueDto(Guid ScaleId, int Value, string? Side = null);

/// <summary>A report field value; <see cref="Side"/> is Right or Left for per-ear or per-eye fields.</summary>
public sealed record FieldValueDto(Guid FieldId, string? Side = null, decimal? Number = null, string? Text = null, DateOnly? Date = null, bool? Bool = null,
    IReadOnlyList<Guid>? OptionIds = null);

public sealed record TestResultDto(string Instrument, DateOnly? Date = null, string? Assessor = null, string? Result = null, Guid? InstrumentId = null);

/// <summary>The common fields of a student diagnosis (diagnoses.md §1). SourceType is GovernmentHospital,
/// PrivateHospitalOrClinic, DiagnosisCentre, MinistryTeam, SchoolTeam or Abroad.</summary>
public sealed record StudentDiagnosisInput(
    Guid DiagnosisId,
    string? ClassificationSystem = null,
    string? ClassificationCode = null,
    DateOnly? DiagnosedOn = null,
    string? SourceType = null,
    string? SourceName = null,
    string? SourceCity = null,
    string? ProfessionalName = null,
    string? ProfessionalSpecialization = null,
    string? ProfessionalLicence = null,
    string? ReportNumber = null,
    DateOnly? ReportDate = null,
    string? ReportLanguage = null,
    string? Recommendations = null,
    DateOnly? ReevaluateOn = null,
    DateOnly? ReportValidUntil = null,
    string? Notes = null,
    IReadOnlyList<Guid>? SubtypeIds = null,
    IReadOnlyList<SeverityValueDto>? Severities = null,
    IReadOnlyList<FieldValueDto>? Values = null,
    IReadOnlyList<TestResultDto>? Tests = null,
    IReadOnlyList<Guid>? PartOfIds = null,
    Guid? CausedById = null);

public sealed record AttachmentItem(Guid Id, string Kind, string FileName, string ContentType, long SizeBytes, DateTimeOffset UploadedAt, Guid? UploadedBy);

public sealed record StatusChangeItem(string? From, string To, string? Reason, DateTimeOffset ChangedAt, Guid? ChangedBy);

/// <summary>A student diagnosis. When <see cref="Limited"/> (a teacher, R12) only the diagnosis, status, primary and
/// severity are filled; report details, values, tests and attachments are empty.</summary>
public sealed record StudentDiagnosisItem(
    Guid Id, Guid StudentId, Guid DiagnosisId, string DiagnosisCode, string DiagnosisNameAr, string DiagnosisNameEn, string CategoryNameAr, string CategoryNameEn,
    string Status, bool IsPrimary, bool Limited, IReadOnlyList<SeverityValueDto> Severities, IReadOnlyList<string> SeverityLabelsAr,
    IReadOnlyList<string> SeverityLabelsEn, StudentDiagnosisInput? Details, IReadOnlyList<AttachmentItem> Attachments, IReadOnlyList<StatusChangeItem> History,
    DateTimeOffset? VerifiedAt, Guid? VerifiedBy, Guid? ReplacesId, DateTimeOffset CreatedAt, Guid? CreatedBy, uint Version);

public sealed record ListStudentDiagnosesQuery(Guid StudentId) : IQuery<IReadOnlyList<StudentDiagnosisItem>>;

public sealed record GetStudentDiagnosisQuery(Guid StudentId, Guid Id) : IQuery<StudentDiagnosisItem>;

/// <summary>Records a diagnosis; <see cref="Status"/> is Suspected (default) or UnderAssessment. A user with only
/// <c>records.suggest</c> may record Suspected only (DX20).</summary>
public sealed record RecordStudentDiagnosisCommand(Guid StudentId, StudentDiagnosisInput Input, string? Status = null) : ICommand<StudentDiagnosisItem>;

public sealed record UpdateStudentDiagnosisCommand(Guid StudentId, Guid Id, StudentDiagnosisInput Input, uint? ExpectedVersion) : ICommand<StudentDiagnosisItem>;

/// <summary><see cref="To"/> is UnderAssessment, Confirmed, RuledOut or NoLongerApplies (DX5).</summary>
public sealed record ChangeDiagnosisStatusCommand(Guid StudentId, Guid Id, string To, string? Reason) : ICommand<StudentDiagnosisItem>;

public sealed record SetPrimaryDiagnosisCommand(Guid StudentId, Guid Id, bool Primary) : ICommand<StudentDiagnosisItem>;

/// <summary>A re-diagnosis: a new record (Under assessment) replacing this one, which becomes NoLongerApplies (DX17).</summary>
public sealed record ReevaluateDiagnosisCommand(Guid StudentId, Guid Id, string? Reason) : ICommand<StudentDiagnosisItem>;

public sealed record DeleteStudentDiagnosisCommand(Guid StudentId, Guid Id) : ICommand;

/// <summary><see cref="Kind"/> is Report, ScoreSheet, Audiogram, EyeReport, GeneticTest, Translation or Other.</summary>
public sealed record UploadAttachmentCommand(Guid StudentId, Guid Id, string Kind, string FileName, byte[] Content) : ICommand<AttachmentItem>;

public sealed record AttachmentFile(Stream Content, string ContentType, string FileName);

public sealed record GetAttachmentQuery(Guid StudentId, Guid Id, Guid AttachmentId) : IQuery<AttachmentFile>;

public sealed record DeleteAttachmentCommand(Guid StudentId, Guid Id, Guid AttachmentId) : ICommand;

// ---------------------------------------------------------------- disability profile (DX11)

public sealed record DisabilityProfile(
    Guid StudentId, Guid? NoorCategoryId, string? DisabilityCardNumber, DateOnly? DisabilityCardExpiry, bool? FamilyHistory, string? FamilyHistoryRelation,
    string? ChronicConditions, uint Version);

public sealed record DisabilityProfileInput(
    Guid? NoorCategoryId = null, string? DisabilityCardNumber = null, DateOnly? DisabilityCardExpiry = null, bool? FamilyHistory = null,
    string? FamilyHistoryRelation = null, string? ChronicConditions = null);

public sealed record GetDisabilityProfileQuery(Guid StudentId) : IQuery<DisabilityProfile>;

public sealed record SetDisabilityProfileCommand(Guid StudentId, DisabilityProfileInput Input) : ICommand<DisabilityProfile>;

/// <summary>What the caller may do on a student's Diagnosis tab (drives the web's buttons).</summary>
public sealed record StudentDiagnosisRights(
    bool CanView, bool Limited, bool CanManage, bool CanSuggest, bool CanVerify, bool CanViewAttachments, bool CanManageCareTeam,
    bool CanViewEvaluations, bool CanManageEvaluations, bool CanFill, bool CanApprove);

public sealed record GetStudentDiagnosisRightsQuery(Guid StudentId) : IQuery<StudentDiagnosisRights>;

// ---------------------------------------------------------------- reports (A8)

public sealed record DiagnosedStudentItem(
    Guid StudentId, string StudentNumber, string StudentNameAr, string? StudentNameEn, Guid StudentDiagnosisId, Guid DiagnosisId, string DiagnosisNameAr,
    string DiagnosisNameEn, string Status, bool IsPrimary, DateOnly? DiagnosedOn, DateOnly? ReevaluateOn, DateOnly? ReportValidUntil);

[RequiresPermission(DiagnosisPermissions.RecordsView)]
public sealed record DiagnosedStudentsQuery(
    Guid BranchId, Guid? CategoryId, Guid? DiagnosisId, string? Status, bool PrimaryOnly, int Page = 1, int PageSize = 50)
    : IQuery<PageResponse<DiagnosedStudentItem>>, IBranchScoped;

[RequiresPermission(DiagnosisPermissions.RecordsView)]
public sealed record ReevaluationDueQuery(Guid BranchId, int WithinDays = 30) : IQuery<IReadOnlyList<DiagnosedStudentItem>>, IBranchScoped;
