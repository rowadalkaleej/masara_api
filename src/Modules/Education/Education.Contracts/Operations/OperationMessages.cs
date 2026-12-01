using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;

namespace Education.Contracts.Operations;

// ------------------------------------------------------------------ grade subjects (BR-EDU-006)

/// <summary>Grade-subject associations, active and inactive, optionally for one program (null: the defaults). With
/// <paramref name="TermId"/>, <c>IsActive</c> and <c>Requirement</c> describe that company term; without it,
/// <c>IsActive</c> means the association is still running (has an open period).</summary>
public sealed record ListGradeSubjectsQuery(Guid? GradeId, Guid? SubjectId, Guid? ProgramId, bool AllPrograms, Guid? TermId = null)
    : IQuery<IReadOnlyList<GradeSubjectItem>>;

public sealed record GradeSubjectItem(
    Guid Id, Guid GradeId, Guid SubjectId, Guid? ProgramId, string Requirement, bool IsActive, IReadOnlyList<GradeSubjectPeriodItem> Periods);

/// <summary>When an association applies: from <c>StartTermId</c> (null: since before terms were tracked) until the
/// term before <c>EndTermId</c> (null: still running).</summary>
public sealed record GradeSubjectPeriodItem(Guid Id, Guid? StartTermId, Guid? EndTermId, string Requirement);

/// <summary>Sets a grade's subjects at once (FR-EDU-053) from company term <paramref name="TermId"/> onwards (null: the
/// current term). Each cell is <c>Mandatory</c>, <c>Elective</c> or null (removed from that term; earlier terms keep
/// it). Cells already in that state, and subjects not listed, are left as they are.</summary>
public sealed record SetGradeSubjectsCommand(Guid GradeId, Guid? ProgramId, IReadOnlyList<GradeSubjectCell> Cells, Guid? TermId = null)
    : ICommand<IReadOnlyList<GradeSubjectItem>>;

public sealed record GradeSubjectCell(Guid SubjectId, string? Requirement);

/// <summary>The "by subject" edit: one subject's grades from company term <paramref name="TermId"/> onwards, same rules
/// as <see cref="SetGradeSubjectsCommand"/>.</summary>
public sealed record SetSubjectGradesCommand(Guid SubjectId, Guid? ProgramId, IReadOnlyList<SubjectGradeCell> Cells, Guid? TermId = null)
    : ICommand<IReadOnlyList<GradeSubjectItem>>;

public sealed record SubjectGradeCell(Guid GradeId, string? Requirement);

/// <summary>Company regular terms of non-archived years, oldest first, for the grade-subject term picker.</summary>
public sealed record ListGradeSubjectTermsQuery : IQuery<IReadOnlyList<GradeSubjectTermItem>>;

/// <summary><c>IsCurrent</c> marks the term a change applies from when none is chosen.</summary>
public sealed record GradeSubjectTermItem(
    Guid Id, Guid AcademicYearId, string YearNameAr, string YearNameEn, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate, bool IsCurrent);

// ------------------------------------------------------------------ branch offerings (BR-EDU-008)

[RequiresPermission(EducationPermissions.OfferingsView)]
public sealed record ListBranchOfferingsQuery(Guid BranchId, string? Kind, Guid? AcademicYearId) : IQuery<IReadOnlyList<OfferingItem>>, IBranchScoped;

public sealed record OfferingItem(
    Guid Id, Guid BranchId, string Kind, Guid DefinitionId, Guid? AcademicYearId, string Status, DateOnly? UnavailableUntil,
    string? NoteAr, string? NoteEn, bool DefinitionActive, DateTimeOffset UpdatedAt, uint Version);

/// <summary>Adds or changes one selection (FR-SEL-01/02). New selections need an active definition.</summary>
[RequiresPermission(EducationPermissions.OfferingsManage)]
public sealed record SetBranchOfferingCommand(Guid BranchId, OfferingInput Input) : ICommand<OfferingItem>, IBranchScoped;

public sealed record OfferingInput(
    string? Kind, Guid DefinitionId, Guid? AcademicYearId, string? Status, DateOnly? UnavailableUntil, string? NoteAr, string? NoteEn);

/// <summary>The company view (FR-EDU-073): every branch the caller may view, with its selections of one kind.</summary>
public sealed record GetOfferingsMatrixQuery(string Kind, Guid? AcademicYearId) : IQuery<SelectionMatrix>;

public sealed record SelectionMatrix(string Kind, IReadOnlyList<MatrixBranch> Branches, IReadOnlyList<MatrixCell> Cells);

public sealed record MatrixBranch(Guid Id, string Code, string NameAr, string NameEn, bool IsActive, bool CanManage);

public sealed record MatrixCell(Guid BranchId, Guid DefinitionId, string Status, DateOnly? UnavailableUntil);

// ------------------------------------------------------------------ facilities (BR-EDU-009)

/// <summary>Facilities of every branch the caller may view (scope filtered), or one branch.</summary>
public sealed record ListFacilitiesQuery(Guid? BranchId, string? Search, string? Status, Guid? FacilityTypeId, int Page = 1, int PageSize = 50)
    : IQuery<PageResponse<FacilityItem>>;

public sealed record FacilityItem(
    Guid Id, Guid BranchId, string Code, string NameAr, string NameEn, Guid FacilityTypeId, int Capacity, string? Building,
    string? Floor, string? Room, string Status, DateOnly? UnavailableUntil);

[RequiresPermission(EducationPermissions.FacilitiesView)]
public sealed record GetFacilityQuery(Guid BranchId, Guid Id) : IQuery<FacilityDetails>, IBranchScoped;

public sealed record FacilityInput(
    string? Code,
    string? NameAr,
    string? NameEn,
    Guid? FacilityTypeId,
    int? Capacity,
    string? Building,
    string? Floor,
    string? Room,
    IReadOnlyList<string>? AccessibilityFeatures,
    string? AccessibilityNotesAr,
    string? AccessibilityNotesEn,
    string? EquipmentAr,
    string? EquipmentEn,
    string? DescriptionAr,
    string? DescriptionEn);

[RequiresPermission(EducationPermissions.FacilitiesManage)]
public sealed record CreateFacilityCommand(Guid BranchId, FacilityInput Input) : ICommand<FacilityDetails>, IRequiresActiveBranch;

[RequiresPermission(EducationPermissions.FacilitiesManage)]
public sealed record UpdateFacilityCommand(Guid BranchId, Guid Id, FacilityInput Input, uint? ExpectedVersion) : ICommand<FacilityDetails>, IBranchScoped;

/// <summary><c>Active</c>, <c>Unavailable</c> (from, optional until, reason) or <c>Inactive</c>.</summary>
[RequiresPermission(EducationPermissions.FacilitiesManage)]
public sealed record SetFacilityStatusCommand(
    Guid BranchId, Guid Id, string? Status, DateOnly? UnavailableFrom, DateOnly? UnavailableUntil, string? ReasonAr, string? ReasonEn)
    : ICommand<FacilityDetails>, IBranchScoped;

public sealed record FacilityDetails(
    Guid Id,
    Guid BranchId,
    string Code,
    string NameAr,
    string NameEn,
    Guid FacilityTypeId,
    int Capacity,
    string? Building,
    string? Floor,
    string? Room,
    IReadOnlyList<string> AccessibilityFeatures,
    string? AccessibilityNotesAr,
    string? AccessibilityNotesEn,
    string? EquipmentAr,
    string? EquipmentEn,
    string? DescriptionAr,
    string? DescriptionEn,
    string Status,
    DateOnly? UnavailableFrom,
    DateOnly? UnavailableUntil,
    string? UnavailableReasonAr,
    string? UnavailableReasonEn,
    int GroupsUsingAsDefault,
    DateTimeOffset CreatedAt,
    uint Version);

// ------------------------------------------------------------------ groups (BR-EDU-010)

public sealed record ListGroupsQuery(Guid? BranchId, Guid? AcademicYearId, string? Status, string? Search, int Page = 1, int PageSize = 50)
    : IQuery<PageResponse<GroupItem>>;

public sealed record GroupItem(
    Guid Id, Guid BranchId, Guid AcademicYearId, string Code, string NameAr, string NameEn, Guid GroupTypeId, Guid? ProgramId,
    Guid? StageId, Guid? GradeId, int Capacity, Guid? DefaultFacilityId, string Status);

[RequiresPermission(EducationPermissions.GroupsView)]
public sealed record GetGroupQuery(Guid BranchId, Guid Id) : IQuery<GroupDetails>, IBranchScoped;

public sealed record GroupInput(
    Guid? AcademicYearId,
    string? Code,
    string? NameAr,
    string? NameEn,
    Guid? GroupTypeId,
    Guid? ProgramId,
    Guid? StageId,
    Guid? GradeId,
    IReadOnlyList<Guid>? DomainIds,
    int? AgeMinMonths,
    int? AgeMaxMonths,
    int? Capacity,
    Guid? DefaultFacilityId,
    string? DescriptionAr,
    string? DescriptionEn);

[RequiresPermission(EducationPermissions.GroupsManage)]
public sealed record CreateGroupCommand(Guid BranchId, GroupInput Input) : ICommand<GroupDetails>, IRequiresActiveBranch;

[RequiresPermission(EducationPermissions.GroupsManage)]
public sealed record UpdateGroupCommand(Guid BranchId, Guid Id, GroupInput Input, uint? ExpectedVersion) : ICommand<GroupDetails>, IBranchScoped;

/// <summary><c>Planned</c>, <c>Active</c> or <c>Closed</c> (FR-EDU-093).</summary>
[RequiresPermission(EducationPermissions.GroupsManage)]
public sealed record SetGroupStatusCommand(Guid BranchId, Guid Id, string? Status) : ICommand<GroupDetails>, IBranchScoped;

/// <summary>Planned copies of chosen groups into another year of the branch (FR-EDU-095). Codes are kept; a code
/// already used in the target year is skipped and reported.</summary>
[RequiresPermission(EducationPermissions.GroupsManage)]
public sealed record CopyGroupsCommand(Guid BranchId, Guid TargetAcademicYearId, IReadOnlyList<Guid> GroupIds) : ICommand<CopyGroupsResult>, IRequiresActiveBranch;

public sealed record CopyGroupsResult(IReadOnlyList<Guid> Created, IReadOnlyList<string> SkippedCodes);

public sealed record GroupDetails(
    Guid Id,
    Guid BranchId,
    Guid AcademicYearId,
    string Code,
    string NameAr,
    string NameEn,
    Guid GroupTypeId,
    Guid? ProgramId,
    Guid? StageId,
    Guid? GradeId,
    IReadOnlyList<Guid> DomainIds,
    int? AgeMinMonths,
    int? AgeMaxMonths,
    int Capacity,
    Guid? DefaultFacilityId,
    string? DescriptionAr,
    string? DescriptionEn,
    string Status,
    IReadOnlyList<string> Warnings,
    DateTimeOffset CreatedAt,
    uint Version);
