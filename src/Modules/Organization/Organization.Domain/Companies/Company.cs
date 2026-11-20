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

    /// <summary>PostgreSQL <c>xmin</c>: the <c>If-Match</c> token of <c>PUT company</c>.</summary>
    public uint Version { get; private set; }

    public static Company Create(string code, string nameAr, string nameEn, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        Code = code.Trim().ToUpperInvariant(),
        NameAr = nameAr.Trim(),
        NameEn = nameEn.Trim(),
        IsActive = true,
        CreatedAt = now,
    };

    /// <summary>The editable profile (BR-ORG-001). The code is fixed at creation.</summary>
    public void Update(string nameAr, string nameEn, string? email, string? phoneNumber, string? address)
    {
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        Email = Optional(email);
        PhoneNumber = Optional(phoneNumber);
        Address = Optional(address);
    }

    public void SetLogo(string? key) => LogoKey = key;

    /// <summary>Display only in release 1 (decision D2): nothing else reads it yet.</summary>
    public void SetActive(bool isActive) => IsActive = isActive;

    internal static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
