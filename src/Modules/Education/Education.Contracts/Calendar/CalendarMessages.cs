using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Education.Contracts.Calendar;

/// <summary>Company academic years (FR-EDU-001). <paramref name="IncludeArchived"/> false hides archived years.</summary>
public sealed record ListAcademicYearsQuery(bool IncludeArchived = false) : IQuery<IReadOnlyList<AcademicYearItem>>;

public sealed record GetAcademicYearQuery(Guid Id) : IQuery<AcademicYearDetails>;

public sealed record AcademicYearInput(string? NameAr, string? NameEn, string? DescriptionAr, string? DescriptionEn, DateOnly? StartDate, DateOnly? EndDate);

public sealed record CreateAcademicYearCommand(AcademicYearInput Input) : ICommand<AcademicYearDetails>;

public sealed record UpdateAcademicYearCommand(Guid Id, AcademicYearInput Input, uint? ExpectedVersion) : ICommand<AcademicYearDetails>;

/// <summary><c>activate</c> (Planned or Completed → Active), <c>complete</c>, <c>archive</c>.</summary>
public sealed record ChangeAcademicYearStatusCommand(Guid Id, string Action) : ICommand<AcademicYearDetails>;

public sealed record AcademicYearItem(
    Guid Id, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate, string Status, int BranchesCurrent, int BranchesClosed);

public sealed record AcademicYearDetails(
    Guid Id,
    string NameAr,
    string NameEn,
    string? DescriptionAr,
    string? DescriptionEn,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    IReadOnlyList<TermItem> Terms,
    IReadOnlyList<BranchYearItem> Branches,
    uint Version);

public sealed record TermItem(
    Guid Id, Guid AcademicYearId, Guid? BranchId, string Kind, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate,
    int Sequence, string Status, uint Version);

public sealed record TermInput(string? Kind, string? NameAr, string? NameEn, DateOnly? StartDate, DateOnly? EndDate, int? Sequence, string? Status);

/// <summary>A company standard term of a year (D5).</summary>
public sealed record CreateCompanyTermCommand(Guid AcademicYearId, TermInput Input) : ICommand<TermItem>;

public sealed record UpdateCompanyTermCommand(Guid TermId, TermInput Input, uint? ExpectedVersion) : ICommand<TermItem>;

public sealed record DeleteCompanyTermCommand(Guid TermId) : ICommand;

/// <summary>A term of a branch's own calendar for a year (D5, only when <c>academic.branchTermsAllowed</c>).</summary>
[RequiresPermission(EducationPermissions.CalendarManageBranch)]
public sealed record CreateBranchTermCommand(Guid BranchId, Guid AcademicYearId, TermInput Input) : ICommand<TermItem>, IBranchScoped;

[RequiresPermission(EducationPermissions.CalendarManageBranch)]
public sealed record UpdateBranchTermCommand(Guid BranchId, Guid TermId, TermInput Input, uint? ExpectedVersion) : ICommand<TermItem>, IBranchScoped;

[RequiresPermission(EducationPermissions.CalendarManageBranch)]
public sealed record DeleteBranchTermCommand(Guid BranchId, Guid TermId) : ICommand, IBranchScoped;

/// <summary>The effective calendar of a branch (FR-EDU-013): every non-archived year with the branch's status and the
/// terms that apply (its own when it has any for the year, else the company's).</summary>
[RequiresPermission(EducationPermissions.CalendarView)]
public sealed record GetBranchCalendarQuery(Guid BranchId) : IQuery<BranchCalendar>, IBranchScoped;

public sealed record BranchCalendar(Guid BranchId, bool BranchTermsAllowed, IReadOnlyList<BranchCalendarYear> Years);

public sealed record BranchCalendarYear(
    Guid AcademicYearId,
    string NameAr,
    string NameEn,
    DateOnly StartDate,
    DateOnly EndDate,
    string YearStatus,
    string BranchStatus,
    DateTimeOffset? StartedAt,
    DateTimeOffset? ClosedAt,
    bool UsesOwnTerms,
    IReadOnlyList<TermItem> Terms);

public sealed record BranchYearItem(Guid BranchId, string Status, DateTimeOffset? StartedAt, DateTimeOffset? ClosedAt);

/// <summary>Starts an active company year in the branch (FR-EDU-002/003). With <paramref name="CloseCurrent"/>, closes
/// the branch's current year in the same transaction (D4).</summary>
[RequiresPermission(EducationPermissions.CalendarManageBranch)]
public sealed record StartBranchYearCommand(Guid BranchId, Guid AcademicYearId, bool CloseCurrent) : ICommand<BranchCalendar>, IBranchScoped;

[RequiresPermission(EducationPermissions.CalendarManageBranch)]
public sealed record CloseBranchYearCommand(Guid BranchId, Guid AcademicYearId) : ICommand<BranchCalendar>, IBranchScoped;

/// <summary>Company administrators reopen a closed branch year (FR-EDU-004).</summary>
[RequiresPermission(EducationPermissions.CalendarManage)]
public sealed record ReopenBranchYearCommand(Guid BranchId, Guid AcademicYearId) : ICommand<BranchCalendar>, IBranchScoped;
