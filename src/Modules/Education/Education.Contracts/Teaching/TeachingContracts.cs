using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Education.Contracts.Teaching;

// Teachers plan T4: what other modules (Students, Plans, Scheduling, Insights) read about teaching.

public sealed record TeacherSpecializationSummary(
    Guid UserId, Guid? PrimarySubjectId, IReadOnlyList<Guid> SubjectIds, IReadOnlyList<Guid> GradeIds, IReadOnlyList<Guid> SpecializationIds);

public sealed record TeachingAssignmentRef(
    Guid Id, Guid UserId, Guid BranchId, Guid AcademicYearId, string Kind, Guid? GradeSubjectId, Guid? GradeId, Guid? SubjectId,
    Guid? GroupId, string Role, Guid? StartTermId, Guid? EndTermId);

public interface ITeacherDirectory
{
    Task<IReadOnlyList<TeacherSpecializationSummary>> GetSpecializationsAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);

    /// <summary>The user's assignments in every branch; with <paramref name="termId"/> only those covering that term.</summary>
    Task<IReadOnlyList<TeachingAssignmentRef>> GetAssignmentsAsync(Guid userId, Guid? termId, CancellationToken ct = default);

    /// <summary>Who taught the grade subject (for the group, or the whole grade) in the branch in the term: the one
    /// answer later scoring relies on.</summary>
    Task<IReadOnlyList<TeachingAssignmentRef>> GetTeachersOfAsync(Guid branchId, Guid gradeSubjectId, Guid? groupId, Guid termId, CancellationToken ct = default);

    /// <summary>Who teaches these groups now, each teacher once for a group: a subject of the group or of its whole grade, or as its class
    /// teacher, in the current term of the current year, by the date in the group's branch. A group of another year has nobody. Someone whose teaching role was taken away
    /// keeps their assignments and is still among them.</summary>
    Task<IReadOnlyList<GroupTeacher>> GetTeachersOfGroupsAsync(IReadOnlyCollection<TaughtGroup> groups, CancellationToken ct = default);
}

/// <param name="GradeId">Of the students that are asked about: a group can have no grade of its own.</param>
public sealed record TaughtGroup(Guid GroupId, Guid GradeId);

public sealed record GroupTeacher(TaughtGroup Group, Guid UserId);

/// <summary>What the signed-in user teaches in a branch; empty for a user with no assignments.</summary>
public sealed record TeachingScope(
    IReadOnlyList<Guid> GradeSubjectIds, IReadOnlyList<Guid> GradeIds, IReadOnlyList<Guid> SubjectIds, IReadOnlyList<Guid> GroupIds)
{
    public static readonly TeachingScope Empty = new([], [], [], []);
}

/// <summary>D7: modules offering a <c>…view_assigned</c> permission filter their rows through this. The assigned view
/// never returns more than the full one.</summary>
public interface ITeachingScope
{
    /// <summary>The caller's assignments in the branch covering <paramref name="termId"/>, or running today when null.</summary>
    Task<TeachingScope> GetCurrentAsync(Guid branchId, Guid? termId, CancellationToken ct = default);
}

public sealed record MyTeaching(
    Guid BranchId, Guid? AcademicYearId, Guid? TermId, IReadOnlyList<TeacherRef> Subjects, IReadOnlyList<TeacherRef> Grades,
    IReadOnlyList<TeachingAssignmentItem> Assignments);

/// <summary>"My teaching": the caller's specialization and their assignments in the branch (the current year and term
/// by default).</summary>
[RequiresPermission(EducationPermissions.AssignmentsViewAssigned)]
public sealed record GetMyTeachingQuery(Guid BranchId, Guid? AcademicYearId, Guid? TermId) : IQuery<MyTeaching>, IBranchScoped;

public sealed record TeacherSpecializationsChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid UserId) : IIntegrationEvent;

public sealed record TeachingAssignmentStarted(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid AssignmentId, Guid UserId, Guid BranchId, Guid AcademicYearId,
    Guid? GradeSubjectId, Guid? GroupId, Guid? StartTermId) : IIntegrationEvent;

/// <summary>The assignment no longer applies from <paramref name="EndTermId"/>; <paramref name="Removed"/> when it
/// was deleted as a mistake (it never covered a term).</summary>
public sealed record TeachingAssignmentEnded(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid AssignmentId, Guid UserId, Guid? EndTermId, bool Removed) : IIntegrationEvent;
