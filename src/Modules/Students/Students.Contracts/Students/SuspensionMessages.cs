using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Students.Contracts.Students;

/// <summary>Suspends an <c>Active</c> student: they have not left, and the guardians are kept out through them until it is lifted.</summary>
/// <param name="Reason">Only the staff read it.</param>
[RequiresPermission(StudentsPermissions.StudentsSuspend)]
public sealed record SuspendStudentCommand(Guid StudentId, string? Reason) : ICommand<StudentDetails>;

/// <summary>Ends the suspension that stands, whatever the status is. A student who is <c>Suspended</c> is <c>Active</c> again; one who left stays so.</summary>
[RequiresPermission(StudentsPermissions.StudentsSuspend)]
public sealed record LiftSuspensionCommand(Guid StudentId) : ICommand<StudentDetails>;

/// <summary>Every suspension of the student, the newest first, for who may view the file.</summary>
public sealed record ListSuspensionsQuery(Guid StudentId) : IQuery<IReadOnlyList<SuspensionItem>>;

/// <param name="EndedAt">When it was lifted. Null while it stands.</param>
/// <param name="IsSuspendedByHidden">Somebody set it whom the caller may not know, by the rule of <c>IVisibleUsers</c>. The answer says it only when it is
/// true.</param>
/// <param name="IsEndedByHidden">The same of who lifted it.</param>
public sealed record SuspensionItem(
    Guid Id, string Reason, DateTimeOffset SuspendedAt, string? SuspendedByName, string? SuspendedByNameEn,
    DateTimeOffset? EndedAt, string? EndedByName, string? EndedByNameEn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsSuspendedByHidden = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsEndedByHidden = false);
