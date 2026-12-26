using SharedKernel;

namespace Diagnosis.Domain.GuardianView;

/// <summary>
/// One time a Supervisor hid a part of a student's diagnosis from the guardian. It names one part: a medical diagnosis, one of
/// its files, an educational diagnosis or a section. It is apart from the part, so that hiding leaves the version of the part as
/// it is. Kept as history: showing the part again records who and when, and hiding it once more is a new row.
/// </summary>
internal sealed class HiddenPart : IAuditable
{
    private HiddenPart()
    {
    }

    public Guid Id { get; private set; }
    public Guid? MedicalDiagnosisId { get; private set; }
    public Guid? MedicalFileId { get; private set; }
    public Guid? EducationalDiagnosisId { get; private set; }
    public Guid? SectionId { get; private set; }
    public Guid HiddenBy { get; private set; }
    public DateTimeOffset HiddenAt { get; private set; }
    public Guid? ShownBy { get; private set; }

    /// <summary>Null while the part is hidden.</summary>
    public DateTimeOffset? ShownAt { get; private set; }

    public static HiddenPart MedicalDiagnosis(Guid id, Guid by, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), MedicalDiagnosisId = id, HiddenBy = by, HiddenAt = now };

    public static HiddenPart MedicalFile(Guid id, Guid by, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), MedicalFileId = id, HiddenBy = by, HiddenAt = now };

    public static HiddenPart EducationalDiagnosis(Guid id, Guid by, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), EducationalDiagnosisId = id, HiddenBy = by, HiddenAt = now };

    public static HiddenPart Section(Guid id, Guid by, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), SectionId = id, HiddenBy = by, HiddenAt = now };

    public void Show(Guid by, DateTimeOffset now)
    {
        ShownBy = by;
        ShownAt = now;
    }
}
