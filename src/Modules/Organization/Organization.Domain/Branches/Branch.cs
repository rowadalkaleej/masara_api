using System.Text.RegularExpressions;
using Organization.Domain.Companies;
using SharedKernel;

namespace Organization.Domain.Branches;

/// <summary>
/// One school branch of the company (BR-001, BR-ORG-002). Never deleted: deactivation keeps its users,
/// settings and history and is reversible.
/// </summary>
internal sealed partial class Branch : IAuditable
{
    public const int NameMaxLength = 200;
    public const int CodeMaxLength = 20;
    public const int CityMaxLength = 100;

    /// <summary>The code rule (decision D5), also enforced by the <c>ck_branches_code</c> check constraint.</summary>
    public const string CodePattern = "^[A-Z0-9-]{2,20}$";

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

    /// <summary>PostgreSQL <c>xmin</c>: the <c>If-Match</c> token of <c>PUT branches/{id}</c>.</summary>
    public uint Version { get; private set; }

    /// <summary>Upper-cases and trims a code as the user typed it; the form it is stored and compared in.</summary>
    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    public static bool IsValidCode(string code) => CodeRegex().IsMatch(NormalizeCode(code));

    public static Branch Create(Guid companyId, string code, string nameAr, string nameEn, string city, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        CompanyId = companyId,
        Code = IsValidCode(code) ? NormalizeCode(code) : throw new ArgumentException("Invalid branch code.", nameof(code)),
        NameAr = nameAr.Trim(),
        NameEn = nameEn.Trim(),
        City = city.Trim(),
        IsActive = true,
        CreatedAt = now,
    };

    /// <summary>The editable profile (BR-ORG-002). The code and company never change.</summary>
    public void Update(string nameAr, string nameEn, string city, string? email, string? phoneNumber, string? address)
    {
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        City = city.Trim();
        Email = Company.Optional(email);
        PhoneNumber = Company.Optional(phoneNumber);
        Address = Company.Optional(address);
    }

    public void SetLogo(string? key) => LogoKey = key;

    /// <summary>Sets or clears the manager (BR-ORG-003). Grants nothing (decision D1). Returns the previous
    /// manager, or the same id when nothing changed.</summary>
    public Guid? SetManager(Guid? userId)
    {
        Guid? previous = ManagerUserId;
        ManagerUserId = userId;
        return previous;
    }

    /// <summary>Returns whether anything changed, so a repeated request raises no second event.</summary>
    public bool Deactivate(Guid? by, DateTimeOffset now)
    {
        if (!IsActive)
        {
            return false;
        }

        IsActive = false;
        DeactivatedAt = now;
        DeactivatedBy = by;
        return true;
    }

    public bool Activate()
    {
        if (IsActive)
        {
            return false;
        }

        IsActive = true;
        DeactivatedAt = null;
        DeactivatedBy = null;
        return true;
    }

    [GeneratedRegex(CodePattern, RegexOptions.CultureInvariant)]
    private static partial Regex CodeRegex();
}
