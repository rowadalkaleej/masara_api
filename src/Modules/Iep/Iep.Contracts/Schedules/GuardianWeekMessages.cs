using BuildingBlocks.Messaging;
using Iep.Contracts.Ieps;

namespace Iep.Contracts.Schedules;

/// <summary>A session as the guardians read it in the week of their child. That it is in a group, or where it stands in the day of the teacher, is not in it.</summary>
/// <param name="Teacher">Who holds it.</param>
/// <param name="Minutes">As it is planned.</param>
/// <param name="Room">Null for none.</param>
/// <param name="MovedFrom">The day that it had when it was moved in an approved week; null when it still has its first one.</param>
public sealed record GuardianWeekSession(IepText Service, GuardianProvider Teacher, int Minutes, string? Room, DateOnly? MovedFrom);

/// <param name="Sessions">At least one, by service.</param>
public sealed record GuardianWeekDay(DateOnly Date, IReadOnlyList<GuardianWeekSession> Sessions);

/// <summary>One school week of a child.</summary>
/// <param name="Today">In the branch of the child.</param>
/// <param name="Days">Only those with a session. Empty while no Supervisor approved the week, and when the guardians are not shown the sessions: nothing says which
/// of these it is.</param>
public sealed record GuardianWeek(DateOnly StartDate, DateOnly EndDate, DateOnly Today, IReadOnlyList<GuardianWeekDay> Days);

/// <summary>The next session of a child in this week.</summary>
public sealed record GuardianNextSession(Guid StudentId, DateOnly Day, IepText Service);

/// <param name="Week">Any day of it; null for the week of today.</param>
public sealed record GetGuardianWeekQuery(Guid StudentId, DateOnly? Week) : IQuery<GuardianWeek>;

/// <summary>For each child of the caller that has one from today on in the approved week of today. The others are not in it.</summary>
public sealed record ListGuardianNextSessionsQuery : IQuery<IReadOnlyList<GuardianNextSession>>;
