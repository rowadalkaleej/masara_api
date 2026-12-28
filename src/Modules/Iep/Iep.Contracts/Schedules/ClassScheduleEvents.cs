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

/// <summary><see cref="By"/> changed sessions of a student, so that their guardians read something else in an approved week, about a day that is close. Raised once
/// for each change and week, however many sessions it moved.</summary>
/// <param name="Day">The first school day of that week. When <paramref name="IsGone"/>, the day on which the session no longer is.</param>
/// <param name="IsGone">The session stands in no approved week any more, or it is Not held.</param>
public sealed record StudentWeekChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, IReadOnlyList<Guid> SessionIds, DateOnly Day, bool IsGone, Guid By) : IIntegrationEvent;
