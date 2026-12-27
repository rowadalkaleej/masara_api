using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>A form that the sessions of the IEP ask (glossary: Session form). An IEP has a form once. It keeps the names; the questions
/// stay in the catalog.</summary>
internal sealed class IepSessionForm : IAuditable
{
    private IepSessionForm()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid SessionFormId { get; private set; }
    public string SessionFormCode { get; private set; } = string.Empty;
    public string SessionFormNameAr { get; private set; } = string.Empty;
    public string SessionFormNameEn { get; private set; } = string.Empty;
    public DateTimeOffset AddedAt { get; private set; }

    /// <summary>Null when the system attached it to the Draft.</summary>
    public Guid? AddedBy { get; private set; }

    public PickedEntry Entry => new(SessionFormId, SessionFormCode, SessionFormNameAr, SessionFormNameEn);

    public static IepSessionForm Of(Guid iepId, PickedEntry form, Guid? by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        SessionFormId = form.Id,
        SessionFormCode = form.Code,
        SessionFormNameAr = form.NameAr,
        SessionFormNameEn = form.NameEn,
        AddedAt = now,
        AddedBy = by,
    };
}
