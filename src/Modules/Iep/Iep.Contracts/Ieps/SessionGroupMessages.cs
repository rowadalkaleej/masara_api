using BuildingBlocks.Messaging;
using Iep.Contracts.Schedules;

namespace Iep.Contracts.Ieps;

// The sessions of different students that one person runs together. That a session is in a group is only said here, in the day and the week of who holds it, and
// in the Class Schedule: it tells of another student.

/// <summary>A session of a group. Its record is read and changed as that of any other session.</summary>
/// <param name="RunningSince">As on <see cref="IepSessionRecord"/>, like <paramref name="IsLeftOpenTooLong"/>.</param>
public sealed record SessionOfGroup(IepStudent Student, Guid IepId, IepSession Session, DateTimeOffset? RunningSince, bool IsLeftOpenTooLong);

/// <param name="Room">Null for none.</param>
/// <param name="Sessions">Those that the caller may record, by the name of the student.</param>
public sealed record SessionGroup(Guid Id, ClassScheduleRoom? Room, IReadOnlyList<SessionOfGroup> Sessions);

/// <summary>For whoever may record a session of it.</summary>
public sealed record GetSessionGroupQuery(Guid GroupId) : IQuery<SessionGroup>;

/// <summary>Starts every Planned session of the group, or none. The caller has to be allowed to record all of these. A refusal names the session and the student
/// that it is about.</summary>
public sealed record StartSessionGroupCommand(Guid GroupId) : ICommand<SessionGroup>;
