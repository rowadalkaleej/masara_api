using SharedKernel;

namespace Education.Domain.Teaching;

/// <summary>
/// A subject a teacher is qualified to teach (teachers plan D3). The teacher is a user (Identity) who holds
/// <c>education.teaching.assignable</c> in a branch; there is no teacher table, only these links keyed by user id.
/// </summary>
internal sealed class TeacherSubject : IAuditable
{
    public Guid UserId { get; init; }
    public Guid SubjectId { get; init; }

    /// <summary>The teacher's main subject, shown first. At most one per teacher.</summary>
    public bool IsPrimary { get; set; }

    public DateTimeOffset AddedAt { get; init; }
    public Guid? AddedBy { get; init; }
}

/// <summary>A grade level a teacher is qualified for (teachers plan D3, D4: grades only, never whole stages).</summary>
internal sealed class TeacherGrade : IAuditable
{
    public Guid UserId { get; init; }
    public Guid GradeId { get; init; }
    public DateTimeOffset AddedAt { get; init; }
    public Guid? AddedBy { get; init; }
}

/// <summary>A professional specialization (معلم تربية خاصة …, <c>education.specializations</c>); optional.</summary>
internal sealed class TeacherSpecialization : IAuditable
{
    public Guid UserId { get; init; }
    public Guid SpecializationId { get; init; }
}

/// <summary>A diagnosis a teacher is specialised in (Diagnosis v2 O2): the list the IEP team is picked from later.
/// The diagnosis lives in the Diagnosis module (checked through the directory, Active only when added).</summary>
internal sealed class TeacherDiagnosis : IAuditable
{
    public Guid UserId { get; init; }
    public Guid DiagnosisId { get; init; }
    public DateTimeOffset AddedAt { get; init; }
    public Guid? AddedBy { get; init; }
}

internal enum AssignmentKind : short
{
    /// <summary>Teaches a grade subject (optionally to one group).</summary>
    Subject = 1,

    /// <summary>Class teacher (رائد الفصل) of a group; no subject.</summary>
    ClassTeacher = 2,
}

internal enum AssignmentRole : short
{
    Lead = 1,
    CoTeacher = 2,
}

/// <summary>
/// Who actually teaches what (teachers plan T3): a teacher (user), a grade subject or a class-teacher slot, in a
/// branch and academic year, over a window of the organization's regular terms: from <see cref="StartTermId"/> (null: the first
/// term of the year) until before <see cref="EndTermId"/> (null: still running), like grade subject periods. Ended,
/// never deleted, once it covered a term that has started, so later scoring can rely on it.
/// </summary>
internal sealed class TeachingAssignment : IAuditable
{
    public const int NoteMaxLength = 300;

    private TeachingAssignment()
    {
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid AcademicYearId { get; private set; }
    public AssignmentKind Kind { get; private set; }
    public Guid? GradeSubjectId { get; private set; }

    /// <summary>Copied from the grade subject (or the group) for filters; never changes.</summary>
    public Guid? GradeId { get; private set; }

    /// <summary>Copied from the grade subject; never changes.</summary>
    public Guid? SubjectId { get; private set; }

    public Guid? GroupId { get; private set; }
    public AssignmentRole Role { get; private set; }
    public Guid? StartTermId { get; private set; }
    public Guid? EndTermId { get; private set; }
    public string? Note { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    public static TeachingAssignment Create(
        Guid userId, Guid branchId, Guid academicYearId, AssignmentKind kind, Guid? gradeSubjectId, Guid? gradeId,
        Guid? subjectId, Guid? groupId, AssignmentRole role, Guid? startTermId, Guid? endTermId, string? note, DateTimeOffset now, Guid? by) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            BranchId = branchId,
            AcademicYearId = academicYearId,
            Kind = kind,
            GradeSubjectId = gradeSubjectId,
            GradeId = gradeId,
            SubjectId = subjectId,
            GroupId = groupId,
            Role = role,
            StartTermId = startTermId,
            EndTermId = endTermId,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            CreatedAt = now,
            CreatedBy = by,
        };

    public void Update(AssignmentRole role, string? note)
    {
        Role = role;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }

    /// <summary>The assignment no longer applies from <paramref name="termId"/> (null: running again).</summary>
    public void EndAt(Guid? termId) => EndTermId = termId;
}
