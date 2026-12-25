using SharedKernel;

namespace Catalog.Domain.AgeRanges;

/// <summary>The IEP template the Head Supervisor marked as the default of an Age range. A range without a mark, or whose
/// marked template is inactive, has the template linked to it first.</summary>
internal sealed class DefaultTemplate : IAuditable
{
    private DefaultTemplate()
    {
    }

    public Guid AgeRangeId { get; private set; }
    public Guid TemplateId { get; private set; }
    public DateTimeOffset MarkedAt { get; private set; }
    public Guid? MarkedBy { get; private set; }

    internal static DefaultTemplate Create(Guid ageRangeId, Guid templateId, DateTimeOffset now, Guid? by) =>
        new() { AgeRangeId = ageRangeId, TemplateId = templateId, MarkedAt = now, MarkedBy = by };

    internal void Mark(Guid templateId, DateTimeOffset now, Guid? by)
    {
        TemplateId = templateId;
        MarkedAt = now;
        MarkedBy = by;
    }
}
