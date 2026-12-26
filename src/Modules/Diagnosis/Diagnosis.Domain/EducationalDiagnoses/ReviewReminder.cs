namespace Diagnosis.Domain.EducationalDiagnoses;

/// <summary>The Supervisors were reminded that the review date of an Under observation outcome has come. One row for each
/// diagnosis, because its date never changes. It is kept beside the diagnosis, which nothing changes after its approval.</summary>
internal sealed class ReviewReminder
{
    private ReviewReminder()
    {
    }

    public Guid EducationalDiagnosisId { get; private set; }
    public DateTimeOffset RemindedAt { get; private set; }

    public static ReviewReminder For(Guid educationalDiagnosisId, DateTimeOffset now) => new() { EducationalDiagnosisId = educationalDiagnosisId, RemindedAt = now };
}
