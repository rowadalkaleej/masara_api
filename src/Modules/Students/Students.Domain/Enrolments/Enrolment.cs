using SharedKernel;

namespace Students.Domain.Enrolments;

internal enum EnrolmentStatus : short
{
    Enrolled = 1,

    /// <summary>Ended by a move to another group or branch; a new enrolment follows.</summary>
    Moved = 2,

    Withdrawn = 3,

    /// <summary>Ended with its year. The student has not left. Runs again when the year is reopened.</summary>
    Completed = 4,
}

/// <summary>
/// A student in a group of a branch for a window of regular terms of one year (students plan ST3). The group is
/// required (S11) and of the enrolment's grade; one enrolment per student per term. Moving ends the row at the
/// term before the move and starts a new one; a move in the enrolment's first term corrects the row instead.
/// </summary>
internal sealed class Enrolment : IAuditable
{
    public const int StudySystemMaxLength = 50;

    private Enrolment()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid AcademicYearId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid GradeId { get; private set; }
    public Guid GroupId { get; private set; }
    public Guid? ProgramId { get; private set; }
    public Guid StartTermId { get; private set; }

    /// <summary>The last term, or <see langword="null"/> while it runs to the end of the year.</summary>
    public Guid? EndTermId { get; private set; }

    public string? StudySystem { get; private set; }
    public EnrolmentStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public uint Version { get; private set; }

    public static Enrolment Start(Guid studentId, Guid academicYearId, Guid branchId, Guid gradeId, Guid groupId, Guid? programId,
        Guid startTermId, string? studySystem, Guid? by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        AcademicYearId = academicYearId,
        BranchId = branchId,
        GradeId = gradeId,
        GroupId = groupId,
        ProgramId = programId,
        StartTermId = startTermId,
        StudySystem = string.IsNullOrWhiteSpace(studySystem) ? null : studySystem.Trim(),
        Status = EnrolmentStatus.Enrolled,
        CreatedAt = now,
        CreatedBy = by,
    };

    /// <summary>Corrects a same-term mistake: the group, grade and programme change in place.</summary>
    public void Correct(Guid gradeId, Guid groupId, Guid? programId)
    {
        GradeId = gradeId;
        GroupId = groupId;
        ProgramId = programId;
    }

    public void End(Guid lastTermId, EnrolmentStatus status)
    {
        EndTermId = lastTermId;
        Status = status;
    }

    /// <summary>Another enrolment covers the terms after this one. An enrolment that had ended already keeps its status: whoever was withdrawn was not moved.</summary>
    public void EndBeforeAnother(Guid lastTermId) =>
        End(lastTermId, Status is EnrolmentStatus.Enrolled or EnrolmentStatus.Completed ? EnrolmentStatus.Moved : Status);

    /// <summary>Its year was completed while it was running. It keeps no last term: it ran to the end of the year.</summary>
    public void Complete() => Status = EnrolmentStatus.Completed;

    /// <summary>The year that completed it was reopened.</summary>
    public void Reopen() => Status = EnrolmentStatus.Enrolled;

    public void SetStudySystem(string? value) => StudySystem = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
