using BuildingBlocks.Events;

namespace Students.Contracts;

// Outbox events (students plan, backend.md "Contracts, events"). Each one notifies the child's guardians with
// access once the Notifications module is built (ST6).

public sealed record StudentRegistered(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid BranchId) : IIntegrationEvent;

/// <summary>Personal data, photo, status or previous schools changed; <see cref="What"/> names the part.</summary>
public sealed record StudentFileChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, string What) : IIntegrationEvent
{
    /// <summary>The <see cref="What"/> of a change of the status.</summary>
    public const string Status = "status";
}

/// <summary>The ID number (and so the student number) changed after an SMS code check (G3).</summary>
public sealed record StudentIdChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId) : IIntegrationEvent;

/// <param name="Status">The student's status by name; <see cref="Applicant"/>, <see cref="Active"/> and <see cref="Suspended"/> are the students
/// the school is working with.</param>
/// <param name="Gender"><c>Male</c> or <c>Female</c>.</param>
/// <param name="IsSuspended">A suspension stands: the guardians are kept out through this student, whatever the status is. It stands also once the student left.</param>
/// <param name="SuspensionEndedAt">When the last suspension that is over ended. Null when there was none.</param>
public sealed record StudentSummary(
    Guid Id, string StudentNumber, string FullNameAr, string? FullNameEn, Guid BranchId, string Status, DateOnly DateOfBirth, string Gender,
    bool IsSuspended = false, DateTimeOffset? SuspensionEndedAt = null)
{
    public const string Applicant = "Applicant";
    public const string Active = "Active";
    public const string Suspended = "Suspended";

    /// <summary>Whether the student still belongs to the school. It says nothing of the guardians: whom they see is asked of
    /// <see cref="IStudentDirectory"/>.</summary>
    public bool IsApplicantOrEnrolled => Status is Applicant or Active or Suspended;
}

/// <summary>What other modules read about students (Notifications: whom to tell, and the child's name).</summary>
public interface IStudentDirectory
{
    Task<IReadOnlyList<StudentSummary>> GetAsync(IEnumerable<Guid> studentIds, CancellationToken ct = default);

    /// <summary>The guardians with access of the student (F4): the users every message about the child goes to. Also once the student has left, but
    /// nobody while a suspension stands.</summary>
    Task<IReadOnlyList<Guid>> GetGuardianUsersAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>The students a user is a guardian of with access, also those who left the school. Not while a suspension stands.</summary>
    Task<IReadOnlySet<Guid>> GetStudentsWithAccessAsync(Guid guardianUserId, CancellationToken ct = default);

    /// <summary>The students a user is a guardian of with access and whose suspension stands: what they saw of them is hidden for now.</summary>
    Task<IReadOnlySet<Guid>> GetSuspendedChildrenAsync(Guid guardianUserId, CancellationToken ct = default);

    /// <summary>The children a guardian sees in the parent area: the students they are a guardian of with access, while
    /// the student is an applicant or active.</summary>
    Task<IReadOnlySet<Guid>> GetChildrenAsync(Guid guardianUserId, CancellationToken ct = default);

    /// <summary>The guardians who see the student among their children now (the rule of <see cref="GetChildrenAsync"/>).</summary>
    Task<IReadOnlyList<Guid>> GetGuardiansSeeingAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>Which of these users see at least one child now (the rule of <see cref="GetChildrenAsync"/>).</summary>
    Task<IReadOnlySet<Guid>> GetGuardiansAmongAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);

    /// <summary>Every student whose file is in the branch now, whatever their status.</summary>
    Task<IReadOnlySet<Guid>> GetIdsInBranchAsync(Guid branchId, CancellationToken ct = default);

    /// <summary>The applicants and enrolled students (<see cref="StudentSummary.IsApplicantOrEnrolled"/>) whose file is in one of these branches now, in one
    /// query.</summary>
    Task<IReadOnlyList<StudentSummary>> GetApplicantsAndEnrolledAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>The group each of these students is in now, in the branch their file is in. A student without a running enrolment is left
    /// out, and one who is enrolled in two years is there twice.</summary>
    Task<IReadOnlyList<StudentGroup>> GetGroupsAsync(IEnumerable<Guid> studentIds, CancellationToken ct = default);

    /// <summary>The grade, group and branch names of an enrolment (for messages about it).</summary>
    Task<EnrolmentSummary?> GetEnrolmentAsync(Guid enrolmentId, CancellationToken ct = default);
}

public sealed record StudentGroup(Guid StudentId, Guid GroupId, Guid GradeId);

public sealed record EnrolmentSummary(
    Guid Id, Guid StudentId, string? GradeNameAr, string? GradeNameEn, string? GroupNameAr, string? GroupNameEn, string? BranchNameAr, string? BranchNameEn);
