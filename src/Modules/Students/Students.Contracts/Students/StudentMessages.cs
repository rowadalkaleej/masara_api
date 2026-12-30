using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Identity.Contracts.Users;

namespace Students.Contracts.Students;

// Students plan ST1: the student file's personal data (fields.md section 1), previous schools and photo.
// Messages by student id are checked against the student's branch in the handler (404 outside it).

/// <summary>The four-part name (الاسم الرباعي) in one language.</summary>
public sealed record StudentNameInput(string? First = null, string? Father = null, string? Grandfather = null, string? Family = null);

public sealed record PassportInput(string? Number = null, string? IssuePlace = null, DateOnly? IssueDate = null, DateOnly? ExpiryDate = null);

/// <summary>The social research form, student part (S5, S13).</summary>
public sealed record SocialResearchInput(
    string? LivesWith = null,
    int? SiblingOrder = null,
    string? PreviousEnvironment = null,
    string? CurrentEnvironment = null,
    bool? HasFriendsOfSameAge = null,
    IReadOnlyList<string>? LeisureActivities = null,
    string? InterestsAndHobbies = null,
    string? GuardianObservations = null,
    string? SocialWorkerObservations = null,
    string? ResearcherName = null,
    DateOnly? ResearchDate = null);

/// <summary>The Noor record as typed by staff (no integration).</summary>
public sealed record NoorInput(
    string? Username = null, string? EducationOffice = null, string? StudySystem = null, string? FileStatus = null, string? RecordStatus = null);

/// <summary>
/// The personal data of a student. <see cref="Gender"/> is <c>Male</c> or <c>Female</c>; <see cref="IdType"/> is
/// <c>NationalId</c>, <c>Iqama</c>, <c>Passport</c> or <c>Other</c>; <see cref="PrimaryLanguage"/> is <c>Arabic</c>,
/// <c>English</c> or <c>Other</c>. The ID number is required and unique (S12); on update it must stay the same (a
/// change goes through the ID change with a code, G3).
/// </summary>
public sealed record StudentInput(
    StudentNameInput? NameAr,
    StudentNameInput? NameEn,
    string? Gender,
    Guid? NationalityId,
    string? IdType,
    string? IdNumber,
    DateOnly? IdIssueDate,
    DateOnly? IdExpiryDate,
    PassportInput? Passport,
    DateOnly? DateOfBirth,
    string? BirthCity = null,
    string? BirthRegion = null,
    Guid? BirthCountryId = null,
    string? PrimaryLanguage = null,
    string? PrimaryLanguageOther = null,
    string? Race = null,
    string? Mobile = null,
    string? HomePhone = null,
    string? WorkPhone = null,
    string? Email = null,
    string? PoBox = null,
    AddressFields? Address = null,
    string? PriorSchooling = null,
    SocialResearchInput? Social = null,
    NoorInput? Noor = null,
    string? Notes = null);

public sealed record StudentListItem(
    Guid Id,
    string StudentNumber,
    Guid BranchId,
    string FullNameAr,
    string? FullNameEn,
    string Gender,
    DateOnly DateOfBirth,
    Guid NationalityId,
    string Status,
    bool HasPhoto,
    Guid? GradeId = null,
    string? GradeNameAr = null,
    string? GradeNameEn = null,
    Guid? GroupId = null,
    string? GroupNameAr = null,
    string? GroupNameEn = null);

/// <summary>Students of a branch. Search matches the Arabic or English name, the student number or the ID
/// number; <paramref name="Status"/> is one of the student statuses; grade and group filter by the running
/// enrolment (of <paramref name="AcademicYearId"/>, the current year by default).</summary>
[RequiresPermission(StudentsPermissions.StudentsView)]
public sealed record ListStudentsQuery(
    Guid BranchId, string? Search, string? Status, int Page = 1, int PageSize = 20, Guid? AcademicYearId = null, Guid? GradeId = null, Guid? GroupId = null)
    : IQuery<PageResponse<StudentListItem>>, IBranchScoped;

/// <summary>The students a teacher teaches in the branch this term (S16, <c>students.view_assigned</c>).</summary>
[RequiresPermission(StudentsPermissions.StudentsViewAssigned)]
public sealed record ListAssignedStudentsQuery(Guid BranchId, string? Search, int Page = 1, int PageSize = 20, Guid? GroupId = null)
    : IQuery<PageResponse<StudentListItem>>, IBranchScoped;

public sealed record PreviousSchoolInput(
    string? SchoolName,
    string? Location = null,
    string? CurriculumType = null,
    string? LicenceNumber = null,
    string? Year = null,
    string? LastGrade = null,
    decimal? Average = null);

public sealed record PreviousSchoolItem(
    Guid Id,
    string SchoolName,
    string? Location,
    string? CurriculumType,
    string? LicenceNumber,
    string? Year,
    string? LastGrade,
    decimal? Average,
    int Sequence);

/// <param name="LeftAt">When the student left the school. Null while they have not, and when it is not known.</param>
public sealed record StudentDetails(
    Guid Id,
    string StudentNumber,
    Guid BranchId,
    string FullNameAr,
    string? FullNameEn,
    StudentNameInput NameAr,
    StudentNameInput NameEn,
    string Gender,
    Guid NationalityId,
    string IdType,
    string IdNumber,
    DateOnly? IdIssueDate,
    DateOnly? IdExpiryDate,
    PassportInput Passport,
    DateOnly DateOfBirth,
    string? BirthCity,
    string? BirthRegion,
    Guid? BirthCountryId,
    string? PrimaryLanguage,
    string? PrimaryLanguageOther,
    string? Race,
    bool HasPhoto,
    string? Mobile,
    string? HomePhone,
    string? WorkPhone,
    string? Email,
    string? PoBox,
    AddressFields Address,
    string? PriorSchooling,
    SocialResearchInput Social,
    NoorInput Noor,
    Guid? FamilyId,
    string Status,
    DateTimeOffset? LeftAt,
    string? Notes,
    IReadOnlyList<PreviousSchoolItem> PreviousSchools,
    DateTimeOffset CreatedAt,
    uint Version);

/// <summary>Registers a student in the branch. <paramref name="Status"/> defaults to <c>Applicant</c>.</summary>
[RequiresPermission(StudentsPermissions.StudentsManage)]
/// <summary>Registers a student with its guardians in one transaction (review fix, S-AC-17): the primary guardian
/// is linked first. An <c>Active</c> student needs at least one guardian; an applicant may get them later.</summary>
public sealed record RegisterStudentCommand(Guid BranchId, StudentInput Student, string? Status = null,
    IReadOnlyList<Families.NewGuardianInput>? Guardians = null)
    : ICommand<StudentDetails>, IBranchScoped, IRequiresActiveBranch;

public sealed record GetStudentQuery(Guid Id) : IQuery<StudentDetails>;

/// <summary>Every audited change of the student, the newest first, for who may view the file and holds <c>audit.view</c>, both in the branch that the
/// student is in now. So after a move to another branch, that one reads what was changed before too, and the old one nothing. It does not say who made
/// a change when the caller cannot open that account.</summary>
public sealed record ListStudentHistoryQuery(Guid StudentId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<AuditEntry>>;

public sealed record UpdateStudentCommand(Guid Id, StudentInput Student, uint? ExpectedVersion) : ICommand<StudentDetails>;

/// <summary>Sets the status (<c>Applicant</c>, <c>Active</c>, <c>Withdrawn</c>, <c>Transferred</c>,
/// <c>Graduated</c>). Not <c>Suspended</c>, and a suspended student only leaves by it. The suspension stands until <see cref="LiftSuspensionCommand"/>: who left
/// meanwhile and is set to <c>Active</c> is <c>Suspended</c> again.</summary>
public sealed record SetStudentStatusCommand(Guid Id, string? Status) : ICommand<StudentDetails>;

public sealed record SetStudentPhotoCommand(Guid Id, byte[] Content) : ICommand<StudentDetails>
{
    public const int MaxBytes = 2 * 1024 * 1024;
}

public sealed record RemoveStudentPhotoCommand(Guid Id) : ICommand<StudentDetails>;

public sealed record StudentPhoto(Stream Content, string ContentType);

public sealed record GetStudentPhotoQuery(Guid Id) : IQuery<StudentPhoto>;

public sealed record ListPreviousSchoolsQuery(Guid StudentId) : IQuery<IReadOnlyList<PreviousSchoolItem>>;

public sealed record AddPreviousSchoolCommand(Guid StudentId, PreviousSchoolInput Input) : ICommand<PreviousSchoolItem>;

public sealed record UpdatePreviousSchoolCommand(Guid StudentId, Guid Id, PreviousSchoolInput Input) : ICommand<PreviousSchoolItem>;

public sealed record RemovePreviousSchoolCommand(Guid StudentId, Guid Id) : ICommand;

/// <summary>Sends a one-time code to the primary guardian's phone before an ID change (G3, H4); answers the masked
/// phone.</summary>
public sealed record RequestStudentIdCodeCommand(Guid StudentId) : ICommand<StudentIdCodeSent>;

public sealed record StudentIdCodeSent(string Phone);

/// <summary>Changes the student's ID (and so the student number, S18) with the code; needs
/// <c>students.id_number.change</c> in the student's branch.</summary>
public sealed record ChangeStudentIdCommand(Guid StudentId, string IdType, string IdNumber, string Code) : ICommand<StudentDetails>, ICommitOnFailure;
