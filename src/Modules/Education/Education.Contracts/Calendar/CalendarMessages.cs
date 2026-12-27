using BuildingBlocks.Events;
using BuildingBlocks.Messaging;

namespace Education.Contracts.Calendar;

/// <summary>The organization's academic years (FR-EDU-001), one calendar for every branch. <paramref name="IncludeArchived"/> false hides archived years.</summary>
public sealed record ListAcademicYearsQuery(bool IncludeArchived = false) : IQuery<IReadOnlyList<AcademicYearItem>>;

public sealed record GetAcademicYearQuery(Guid Id) : IQuery<AcademicYearDetails>;

public sealed record AcademicYearInput(string? NameAr, string? NameEn, string? DescriptionAr, string? DescriptionEn, DateOnly? StartDate, DateOnly? EndDate);

public sealed record CreateAcademicYearCommand(AcademicYearInput Input) : ICommand<AcademicYearDetails>;

public sealed record UpdateAcademicYearCommand(Guid Id, AcademicYearInput Input, uint? ExpectedVersion) : ICommand<AcademicYearDetails>;

/// <summary><c>activate</c> (Planned or Completed → Active: starts or reopens the year for every branch; only while no
/// other year is active), <c>complete</c> (closes it for every branch), <c>archive</c>.</summary>
public sealed record ChangeAcademicYearStatusCommand(Guid Id, string Action) : ICommand<AcademicYearDetails>;

public sealed record AcademicYearItem(
    Guid Id, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate, string Status);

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
    uint Version);

public sealed record TermItem(
    Guid Id, Guid AcademicYearId, string Kind, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate,
    int Sequence, string Status, uint Version);

public sealed record TermInput(string? Kind, string? NameAr, string? NameEn, DateOnly? StartDate, DateOnly? EndDate, int? Sequence, string? Status);

/// <summary>A term of a year (one calendar for every branch).</summary>
public sealed record CreateTermCommand(Guid AcademicYearId, TermInput Input) : ICommand<TermItem>;

public sealed record UpdateTermCommand(Guid TermId, TermInput Input, uint? ExpectedVersion) : ICommand<TermItem>;

public sealed record DeleteTermCommand(Guid TermId) : ICommand;

/// <summary>A year was started, completed, reopened or archived. A handler asks <see cref="IEducationDirectory.KeepYearAsync"/> what the
/// year is now: it can have changed again since.</summary>
public sealed record AcademicYearStatusChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid AcademicYearId) : IIntegrationEvent;
