using SharedKernel;

namespace Organization.Domain.Companies;

/// <summary>
/// The school group (BR-ORG-001). Release 1 has exactly one, seeded from configuration on first start;
/// every branch still carries its <see cref="Id"/> so a second company needs no migration.
/// </summary>
internal sealed class Company : IAuditable
{
    public const int NameMaxLength = 200;
    public const int CodeMaxLength = 20;

    // EF Core.
    private Company()
    {
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public string? LogoKey { get; private set; }
    public string? Email { get; private set; }
    public string? PhoneNumber { get; private set; }
    public string? Address { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Company Create(string code, string nameAr, string nameEn, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        Code = code.Trim().ToUpperInvariant(),
        NameAr = nameAr.Trim(),
        NameEn = nameEn.Trim(),
        IsActive = true,
        CreatedAt = now,
    };
}
