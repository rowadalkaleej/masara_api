namespace Iep.Domain.Ieps;

/// <summary>Somebody had an IEP printed. A log.</summary>
internal sealed class IepPrinting
{
    private IepPrinting()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid PrintedBy { get; private set; }
    public DateTimeOffset PrintedAt { get; private set; }

    public static IepPrinting Of(Guid iepId, Guid by, DateTimeOffset now) => new() { Id = Guid.CreateVersion7(), IepId = iepId, PrintedBy = by, PrintedAt = now };
}
