using SharedKernel;

namespace Organization.Domain.Branches;

/// <summary>
/// One school branch of the company (BR-001, BR-ORG-002). Never deleted: deactivation keeps its users,
/// settings and history and is reversible.
/// </summary>
internal sealed class Branch : IAuditable
{
    public const int NameMaxLength = 200;
    public const int CodeMaxLength = 20;
    public const int CityMaxLength = 100;

    // EF Core.
    private Branch()
    {
    }

    public Guid Id { get; private set; }
    public Guid CompanyId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public string City { get; private set; } = string.Empty;
    public Guid? ManagerUserId { get; private set; }
    public string? Email { get; private set; }
    public string? PhoneNumber { get; private set; }
    public string? Address { get; private set; }
    public string? LogoKey { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset? DeactivatedAt { get; private set; }
    public Guid? DeactivatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Branch Create(Guid companyId, string code, string nameAr, string nameEn, string city, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        CompanyId = companyId,
        Code = code.Trim().ToUpperInvariant(),
        NameAr = nameAr.Trim(),
        NameEn = nameEn.Trim(),
        City = city.Trim(),
        IsActive = true,
        CreatedAt = now,
    };

    public void Deactivate(Guid? by, DateTimeOffset now)
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        DeactivatedAt = now;
        DeactivatedBy = by;
    }

    public void Activate()
    {
        IsActive = true;
        DeactivatedAt = null;
        DeactivatedBy = null;
    }
}
