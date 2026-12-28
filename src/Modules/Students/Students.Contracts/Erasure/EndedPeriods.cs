using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Students.Contracts.Erasure;

/// <summary>The students whose data was kept long enough, worked out now.</summary>
[RequiresPermission(StudentsPermissions.ErasureDecide)]
public sealed record ListEndedPeriodsQuery : IQuery<EndedPeriods>;

/// <summary>Erases one student of that list.</summary>
/// <param name="Parts">What the list said goes. Refused when it is something else by now.</param>
[RequiresPermission(StudentsPermissions.ErasureDecide)]
public sealed record EraseEndedPeriodCommand(Guid StudentId, IReadOnlyList<string>? Parts) : ICommand<ErasedStudent>;

/// <param name="Ended">Can be erased.</param>
/// <param name="OnHold">Would be among them without a hold.</param>
/// <param name="WithoutDay">Never erased from here: it is not sure from when their period counts. No day of leaving was kept, they were at the school once and applied again, or
/// something of an applicant does not say when it changed.</param>
public sealed record EndedPeriods(IReadOnlyList<EndedPeriodItem> Ended, IReadOnlyList<EndedPeriodItem> OnHold, IReadOnlyList<StudentWithoutDay> WithoutDay);

/// <param name="Period"><c>Rest</c>, <c>Medical</c>, or <c>Applicant</c> for one who never enrolled.</param>
/// <param name="EndedOn">The last day of that period.</param>
/// <param name="Parts">What goes: names of <see cref="ErasureParts"/>.</param>
/// <param name="HasOpenRequest">A request waits for a decision, which comes first.</param>
public sealed record EndedPeriodItem(
    Guid StudentId, string NameAr, string? NameEn, string StudentNumber, Guid BranchId, string Status, DateOnly? LeftOn, string Period, DateOnly EndedOn,
    IReadOnlyList<string> Parts, bool HasOpenRequest);

/// <param name="LastLeftOn">When they left, for one who applied again. No period counts from it.</param>
public sealed record StudentWithoutDay(Guid StudentId, string NameAr, string? NameEn, string StudentNumber, Guid BranchId, string Status, DateOnly? LastLeftOn);

/// <summary>Once a year, when somebody is on the list.</summary>
public sealed record ErasurePeriodsEnded(Guid EventId, DateTimeOffset OccurredAtUtc, int Students) : IIntegrationEvent;
