using Students.Domain.Scores;
using Students.Domain.Students;

namespace Students.Domain.Erasure;

/// <summary>
/// What stays of an erased student for analysis (masara_docs, ADR 1). Nothing here leads to the student: no id of a row that was theirs, no moment, no
/// text that somebody wrote. The ids are random, because the usual ones hold the time. The rows never change.
/// </summary>
internal sealed class AnonymousStudent
{
    /// <summary>Shared with the anonymous rows of the other modules.</summary>
    public Guid Id { get; init; }
    public StudentGender Gender { get; init; }

    /// <summary>As typed. Null when nobody typed one too.</summary>
    public string? City { get; init; }

    /// <summary>Those that applied when the student was erased.</summary>
    public Guid[] DiagnosisIds { get; init; } = [];
    public Guid[] CategoryIds { get; init; } = [];
    public Broadness Broadness { get; init; }
}

/// <summary>An enrolment of an <see cref="AnonymousStudent"/>. Without a grade it has no programme either, which would name one.</summary>
internal sealed class AnonymousEnrolment
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid AnonymousStudentId { get; init; }
    public Guid AcademicYearId { get; init; }
    public Guid BranchId { get; init; }

    /// <summary>In whole years on the first day of the school year. The same number twice unless it was made a range, and null when even that was too rare.</summary>
    public int? AgeFrom { get; init; }
    public int? AgeTo { get; init; }
    public Guid? GradeId { get; init; }
    public Guid? StageId { get; init; }
    public Guid? ProgramId { get; init; }
    public Enrolments.EnrolmentStatus Status { get; init; }
}

/// <summary>A mark or a mastery level. It names the subject and not the grade subject, which would name the grade.</summary>
internal sealed class AnonymousMark
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid AnonymousStudentId { get; init; }
    public Guid AcademicYearId { get; init; }
    public Guid SubjectId { get; init; }

    /// <summary>Which term of the year, from 1.</summary>
    public int TermSequence { get; init; }
    public decimal? MaxMark { get; init; }
    public decimal? Mark { get; init; }
    public bool IsAbsent { get; init; }
    public bool IsExempt { get; init; }

    /// <summary>Only of a mastery level, like <see cref="MasteryLevelId"/>.</summary>
    public int? Period { get; init; }
    public Guid? MasteryLevelId { get; init; }
    public ScoreStatus Status { get; init; }
}

internal sealed class AnonymousYearResult
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid AnonymousStudentId { get; init; }
    public Guid AcademicYearId { get; init; }
    public decimal? ConductMark { get; init; }
    public decimal? TotalWeighted { get; init; }
    public decimal? Average { get; init; }
    public decimal? Gpa { get; init; }
    public Guid? GeneralGradeId { get; init; }
    public YearOutcome? Result { get; init; }
    public int? Session { get; init; }
    public ScoreStatus Status { get; init; }
}

/// <summary>That a student was erased, by whom and why. It keeps the bare id of the student, so that a backup that is restored can be erased again, and
/// names nobody else.</summary>
internal sealed class StudentErasureRecord
{
    public const int ReasonMaxLength = 20;

    /// <summary>The student was erased before, and a restored backup brought them back. It is no <c>ErasureReason</c>: nobody can ask for it.</summary>
    public const string BackupRestored = "BackupRestored";

    public Guid Id { get; init; }
    public Guid StudentId { get; init; }
    public bool Rest { get; init; }
    public bool Medical { get; init; }
    public string Reason { get; init; } = string.Empty;
    public DateTimeOffset ErasedAt { get; init; }

    /// <summary>Null for a job.</summary>
    public Guid? ErasedBy { get; init; }
}

/// <summary>That the erasure ledger of this database was made, in the one row of its table. From then on a ledger that is not there is lost.</summary>
internal sealed class ErasureLedgerMark
{
    public const int OnlyId = 1;

    public int Id { get; init; } = OnlyId;
    public DateTimeOffset MadeAt { get; init; }
}

/// <summary>A file of an erased student that is still to be deleted, which no transaction can do. The row goes once the file is gone.</summary>
internal sealed class FileToDelete
{
    public const int KeyMaxLength = 200;

    public string StorageKey { get; init; } = string.Empty;
    public DateTimeOffset AddedAt { get; init; }
}
