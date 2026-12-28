namespace Diagnosis.Contracts.SupervisorWork;

/// <summary>What the Supervisors of a student deal with, one of them for all.</summary>
public enum SupervisorWorkKind
{
    /// <summary>A referral to accept or decline.</summary>
    Referral,

    /// <summary>A report that a guardian uploaded, to accept.</summary>
    GuardianUpload,

    /// <summary>A Submitted educational diagnosis, to approve or to return a section of.</summary>
    SubmittedDiagnosis,

    /// <summary>A medical diagnosis whose report has not come by the date the Supervisors were reminded on.</summary>
    ExpectedReport,

    /// <summary>An approved educational diagnosis whose review date the Supervisors were reminded of, with no re-diagnosis started
    /// since.</summary>
    ReviewDate,

    /// <summary>A student whose re-diagnosis is due on the date the Supervisors were reminded on, and not started.</summary>
    ReDiagnosisDue,

    /// <summary>An approved educational diagnosis with no re-diagnosis started since. It waits only for those who were told that a
    /// medical diagnosis was added after the approval: here every such diagnosis is listed.</summary>
    AddedMedicalDiagnosis,

    /// <summary>A student with a section whose assignee is no longer on the care team.</summary>
    SectionsToReassign,
}

/// <param name="SubjectId">The id of what the kind names: a referral, an upload, a medical or educational diagnosis, or the
/// student.</param>
public sealed record WaitingWork(SupervisorWorkKind Kind, Guid SubjectId);

/// <summary>The same with the student and the moment since which it waits. A date that was reached waits since the Supervisors were reminded of it.</summary>
public sealed record WaitingWorkSince(SupervisorWorkKind Kind, Guid SubjectId, Guid StudentId, DateTimeOffset Since);

/// <summary>What waits for the Supervisors, for the module that tells them and for the one that lists it. When something may not wait any more,
/// <see cref="SupervisorWorkChanged"/> is raised.</summary>
public interface ISupervisorWork
{
    /// <summary>All that waits now about the student.</summary>
    Task<IReadOnlyCollection<WaitingWork>> GetWaitingAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>What waits now about these students: <see cref="SupervisorWorkKind.Referral"/>, <see cref="SupervisorWorkKind.GuardianUpload"/>,
    /// <see cref="SupervisorWorkKind.SubmittedDiagnosis"/>, <see cref="SupervisorWorkKind.ReviewDate"/> and <see cref="SupervisorWorkKind.ReDiagnosisDue"/>. The
    /// other kinds are not in it. Whoever asks decides who may see it.</summary>
    Task<IReadOnlyList<WaitingWorkSince>> GetSinceAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}
