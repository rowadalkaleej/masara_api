using BuildingBlocks.Events;

namespace Students.Contracts;

// Outbox events (students plan, backend.md "Contracts, events"). Each one notifies the child's guardians with
// access once the Notifications module is built (ST6).

public sealed record StudentRegistered(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid BranchId) : IIntegrationEvent;

/// <summary>Personal data, photo, status or previous schools changed; <see cref="What"/> names the part.</summary>
public sealed record StudentFileChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, string What) : IIntegrationEvent;

/// <summary>The ID number (and so the student number) changed after an SMS code check (G3).</summary>
public sealed record StudentIdChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId) : IIntegrationEvent;

public sealed record StudentSummary(Guid Id, string StudentNumber, string FullNameAr, string? FullNameEn, Guid BranchId);

/// <summary>What other modules read about students (Notifications: whom to tell, and the child's name).</summary>
public interface IStudentDirectory
{
    Task<IReadOnlyList<StudentSummary>> GetAsync(IEnumerable<Guid> studentIds, CancellationToken ct = default);

    /// <summary>The guardians with access of the student (F4): the users every message about the child goes to.</summary>
    Task<IReadOnlyList<Guid>> GetGuardianUsersAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>The grade, group and branch names of an enrolment (for messages about it).</summary>
    Task<EnrolmentSummary?> GetEnrolmentAsync(Guid enrolmentId, CancellationToken ct = default);

    /// <summary>The students <paramref name="userId"/> teaches in the branch this term (the <c>view_assigned</c> rule,
    /// S16), for the Diagnosis module's access check.</summary>
    Task<IReadOnlySet<Guid>> GetTaughtStudentIdsAsync(Guid userId, Guid branchId, CancellationToken ct = default);

    /// <summary>Whether the user is a guardian with access of the student (the parent area).</summary>
    Task<bool> IsGuardianWithAccessAsync(Guid userId, Guid studentId, CancellationToken ct = default);

    /// <summary>The student's running enrolment (year, grade, group), or null.</summary>
    Task<CurrentEnrolment?> GetCurrentEnrolmentAsync(Guid studentId, CancellationToken ct = default);
}

public sealed record CurrentEnrolment(Guid StudentId, Guid BranchId, Guid AcademicYearId, Guid GradeId, Guid GroupId);

public sealed record EnrolmentSummary(
    Guid Id, Guid StudentId, string? GradeNameAr, string? GradeNameEn, string? GroupNameAr, string? GroupNameEn, string? BranchNameAr, string? BranchNameEn);
