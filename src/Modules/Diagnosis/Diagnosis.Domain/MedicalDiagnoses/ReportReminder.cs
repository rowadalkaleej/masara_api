namespace Diagnosis.Domain.MedicalDiagnoses;

/// <summary>The Supervisors were reminded that the report of a medical diagnosis was expected on this date. One row for each
/// record and date, so that a date is told once and a changed one again. It is kept beside the record: a reminder changes
/// nothing a Supervisor may be editing.</summary>
internal sealed class ReportReminder
{
    private ReportReminder()
    {
    }

    public Guid MedicalDiagnosisId { get; private set; }
    public DateOnly ExpectedOn { get; private set; }
    public DateTimeOffset RemindedAt { get; private set; }

    public static ReportReminder For(Guid medicalDiagnosisId, DateOnly expectedOn, DateTimeOffset now) => new()
    {
        MedicalDiagnosisId = medicalDiagnosisId,
        ExpectedOn = expectedOn,
        RemindedAt = now,
    };
}
