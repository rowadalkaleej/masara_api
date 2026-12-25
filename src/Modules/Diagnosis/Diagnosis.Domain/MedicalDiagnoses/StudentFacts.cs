using SharedKernel;

namespace Diagnosis.Domain.MedicalDiagnoses;

/// <summary>
/// What is kept once for a student instead of on each medical diagnosis: the Noor special education category and the
/// disability card. The audit log says who, when and which fact changed, without the category and the card number.
/// </summary>
internal sealed class StudentFacts : IAuditable
{
    public const int NoorCategoryMaxLength = 200;
    public const int CardNumberMaxLength = 50;

    private StudentFacts()
    {
    }

    public Guid StudentId { get; private set; }

    [AuditIgnore]
    public string? NoorCategory { get; private set; }

    [AuditIgnore]
    public string? DisabilityCardNumber { get; private set; }
    public DateOnly? DisabilityCardExpiry { get; private set; }
    public Guid UpdatedBy { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint Version { get; private set; }

    public static StudentFacts For(Guid studentId) => new() { StudentId = studentId };

    public void Save(string? noorCategory, string? cardNumber, DateOnly? cardExpiry, Guid by, DateTimeOffset now)
    {
        NoorCategory = OptionalText.Clean(noorCategory);
        DisabilityCardNumber = OptionalText.Clean(cardNumber);
        DisabilityCardExpiry = cardExpiry;
        UpdatedBy = by;
        UpdatedAt = now;
    }
}
