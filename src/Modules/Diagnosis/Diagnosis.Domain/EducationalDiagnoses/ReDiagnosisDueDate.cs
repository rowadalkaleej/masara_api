using SharedKernel;

namespace Diagnosis.Domain.EducationalDiagnoses;

/// <summary>When the Supervisors want to be reminded to start a re-diagnosis. It belongs to the student and starts nothing by
/// itself. The row stays when the date is taken back, and when a re-diagnosis starts, which clears it.</summary>
internal sealed class ReDiagnosisDueDate : IAuditable
{
    private ReDiagnosisDueDate()
    {
    }

    public Guid StudentId { get; private set; }
    public DateOnly? DueOn { get; private set; }

    /// <summary>Who changed it last, also by starting a re-diagnosis.</summary>
    public Guid SetBy { get; private set; }
    public DateTimeOffset SetAt { get; private set; }
    public uint Version { get; private set; }

    public static ReDiagnosisDueDate For(Guid studentId) => new() { StudentId = studentId };

    public void Set(DateOnly? dueOn, Guid by, DateTimeOffset now)
    {
        DueOn = dueOn;
        SetBy = by;
        SetAt = now;
    }
}

/// <summary>The Supervisors were reminded that a re-diagnosis is due on this date. One row for each student and date, so that a
/// date is told once and a changed one again. It is kept beside the date: a reminder changes nothing a Supervisor may be
/// editing.</summary>
internal sealed class ReDiagnosisReminder
{
    private ReDiagnosisReminder()
    {
    }

    public Guid StudentId { get; private set; }
    public DateOnly DueOn { get; private set; }
    public DateTimeOffset RemindedAt { get; private set; }

    public static ReDiagnosisReminder For(Guid studentId, DateOnly dueOn, DateTimeOffset now) =>
        new() { StudentId = studentId, DueOn = dueOn, RemindedAt = now };
}
