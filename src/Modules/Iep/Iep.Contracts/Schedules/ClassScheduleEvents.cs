using BuildingBlocks.Events;

namespace Iep.Contracts.Schedules;

/// <summary><see cref="By"/> approved the Class Schedule of a week, from <see cref="FirstDay"/> to <see cref="LastDay"/>. Raised once for each week.</summary>
/// <param name="TeacherIds">Who holds a Planned session in the week.</param>
/// <param name="SessionCounts">How many each of them holds, in the same order.</param>
public sealed record ClassScheduleApproved(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid BranchId, DateOnly FirstDay, DateOnly LastDay, IReadOnlyList<Guid> TeacherIds,
    IReadOnlyList<int> SessionCounts, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> changed something in an approved week that concerns these teachers: a session of theirs, or the order of a day. Raised once for
/// each change and week. The log of the week says what changed.</summary>
public sealed record ClassScheduleChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid BranchId, DateOnly FirstDay, IReadOnlyList<Guid> TeacherIds, Guid By) : IIntegrationEvent;
