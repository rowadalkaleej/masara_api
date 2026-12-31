using SharedKernel;

namespace Students.Domain.Scores;

/// <summary>Where a mark stands in the score workflow (S16): entered, handed in, approved. Parents see a mark only
/// once it is approved and its sheet is published.</summary>
internal enum ScoreStatus : short
{
    Draft = 1,
    Submitted = 2,
    Approved = 3,
}

/// <summary>The year's outcome printed on the certificate (layout B).</summary>
internal enum YearOutcome : short
{
    Passed = 1,
    PassedSecondSession = 2,
    Repeat = 3,
}

/// <summary>The shared workflow columns of marks and mastery levels.</summary>
internal abstract class ScoreEntryBase : IAuditable
{
    public Guid Id { get; protected set; }
    public Guid EnrolmentId { get; protected set; }
    public Guid StudentId { get; protected set; }
    public Guid GradeSubjectId { get; protected set; }
    public Guid TermId { get; protected set; }
    public ScoreStatus Status { get; private set; } = ScoreStatus.Draft;
    public Guid? EnteredBy { get; private set; }
    public DateTimeOffset EnteredAt { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }

    /// <summary>Set when the sheet is published; parents see the entry only then (S16).</summary>
    public DateTimeOffset? PublishedAt { get; private set; }

    public uint Version { get; private set; }

    /// <summary>False for an entry that was cleared again.</summary>
    public abstract bool HasValue { get; }

    /// <summary>A new enrolment of the student covers the term of the entry, or takes the place of the one that it hangs on. Nothing else changes: nobody entered or approved it again.</summary>
    public void GoAlongTo(Guid enrolmentId) => EnrolmentId = enrolmentId;

    /// <summary>Records who changed the entry. A change before approval sends it back to draft; an approver's change
    /// of an approved entry keeps it approved (audited).</summary>
    protected void Touch(Guid? by, DateTimeOffset now)
    {
        EnteredBy = by;
        EnteredAt = now;
        if (Status == ScoreStatus.Submitted)
        {
            Status = ScoreStatus.Draft;
        }
    }

    public bool Submit()
    {
        if (Status != ScoreStatus.Draft)
        {
            return false;
        }

        Status = ScoreStatus.Submitted;
        return true;
    }

    public bool Approve(Guid? by, DateTimeOffset now)
    {
        if (Status == ScoreStatus.Approved)
        {
            return false;
        }

        Status = ScoreStatus.Approved;
        ApprovedBy = by;
        ApprovedAt = now;
        return true;
    }

    public bool Publish(DateTimeOffset now)
    {
        if (Status != ScoreStatus.Approved || PublishedAt is not null)
        {
            return false;
        }

        PublishedAt = now;
        return true;
    }
}

/// <summary>One mark of a grade-subject component (layouts A and B): 0 to the component's maximum, or absent, or
/// exempt. One row per enrolment, grade subject and component.</summary>
internal sealed class SubjectScore : ScoreEntryBase
{
    private SubjectScore()
    {
    }

    public Guid ComponentId { get; private set; }
    public decimal? Mark { get; private set; }
    public bool IsAbsent { get; private set; }
    public bool IsExempt { get; private set; }

    public static SubjectScore Create(Guid enrolmentId, Guid studentId, Guid gradeSubjectId, Guid componentId, Guid termId) => new()
    {
        Id = Guid.CreateVersion7(),
        EnrolmentId = enrolmentId,
        StudentId = studentId,
        GradeSubjectId = gradeSubjectId,
        ComponentId = componentId,
        TermId = termId,
    };

    /// <summary>Sets the mark; returns whether anything changed.</summary>
    public bool Set(decimal? mark, bool isAbsent, bool isExempt, Guid? by, DateTimeOffset now)
    {
        decimal? value = isAbsent || isExempt ? null : mark;
        if (value == Mark && isAbsent == IsAbsent && isExempt == IsExempt && EnteredAt != default)
        {
            return false;
        }

        Mark = value;
        IsAbsent = isAbsent;
        IsExempt = isExempt;
        Touch(by, now);
        return true;
    }

    public override bool HasValue => Mark is not null || IsAbsent || IsExempt;
}

/// <summary>A subject's mastery level in a term period (layout C).</summary>
internal sealed class SubjectTermLevel : ScoreEntryBase
{
    public const int MaxPeriods = 4;

    private SubjectTermLevel()
    {
    }

    public int Period { get; private set; }
    public Guid? MasteryLevelId { get; private set; }

    public static SubjectTermLevel Create(Guid enrolmentId, Guid studentId, Guid gradeSubjectId, Guid termId, int period) => new()
    {
        Id = Guid.CreateVersion7(),
        EnrolmentId = enrolmentId,
        StudentId = studentId,
        GradeSubjectId = gradeSubjectId,
        TermId = termId,
        Period = period,
    };

    public bool Set(Guid? masteryLevelId, Guid? by, DateTimeOffset now)
    {
        if (masteryLevelId == MasteryLevelId && EnteredAt != default)
        {
            return false;
        }

        MasteryLevelId = masteryLevelId;
        Touch(by, now);
        return true;
    }

    public override bool HasValue => MasteryLevelId is not null;
}

/// <summary>A student's result for an academic year (S14): the calculated totals are stored when the result is
/// saved, then approved (locked for anyone without <c>results.approve</c>) and published to parents.</summary>
internal sealed class YearResult : IAuditable
{
    public const int NoteMaxLength = 1000;

    private YearResult()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid AcademicYearId { get; private set; }

    /// <summary>The enrolment the result was last saved from (the student's last of the year).</summary>
    public Guid EnrolmentId { get; private set; }

    public decimal? ConductMark { get; private set; }
    public string? AttendanceNote { get; private set; }
    public decimal? TotalWeighted { get; private set; }
    public decimal? Average { get; private set; }
    public decimal? Gpa { get; private set; }
    public Guid? GeneralGradeId { get; private set; }
    public YearOutcome? Result { get; private set; }
    public int? Session { get; private set; }
    public string? GeneralNote { get; private set; }
    public DateOnly? IssuedOn { get; private set; }
    public ScoreStatus Status { get; private set; } = ScoreStatus.Draft;
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public uint Version { get; private set; }

    public static YearResult Create(Guid studentId, Guid academicYearId) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        AcademicYearId = academicYearId,
    };

    public void Set(Guid enrolmentId, decimal? conductMark, string? attendanceNote, YearOutcome? result, int? session, string? generalNote, DateOnly? issuedOn)
    {
        EnrolmentId = enrolmentId;
        ConductMark = conductMark;
        AttendanceNote = string.IsNullOrWhiteSpace(attendanceNote) ? null : attendanceNote.Trim();
        Result = result;
        Session = session;
        GeneralNote = string.IsNullOrWhiteSpace(generalNote) ? null : generalNote.Trim();
        IssuedOn = issuedOn;
    }

    /// <summary>Another enrolment of the student took the place of the one that the result was saved from. Nothing else changes.</summary>
    public void GoAlongTo(Guid enrolmentId) => EnrolmentId = enrolmentId;

    public void SetCalculated(decimal? totalWeighted, decimal? average, decimal? gpa, Guid? generalGradeId)
    {
        TotalWeighted = totalWeighted;
        Average = average;
        Gpa = gpa;
        GeneralGradeId = generalGradeId;
    }

    public void Approve(Guid? by, DateTimeOffset now)
    {
        Status = ScoreStatus.Approved;
        ApprovedBy = by;
        ApprovedAt = now;
    }

    public bool Publish(DateTimeOffset now)
    {
        if (Status != ScoreStatus.Approved || PublishedAt is not null)
        {
            return false;
        }

        PublishedAt = now;
        return true;
    }
}
