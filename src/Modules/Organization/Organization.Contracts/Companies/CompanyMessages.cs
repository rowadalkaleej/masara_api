using BuildingBlocks.Messaging;

namespace Organization.Contracts.Companies;

/// <summary>What anyone may see, signed in or not (decision D3): the sign-in page and the header.
/// <paramref name="LogoVersion"/> is null without a logo and changes with every upload.</summary>
public sealed record PublicCompany(string Code, string NameAr, string NameEn, string? LogoVersion);

public sealed record GetPublicCompanyQuery : IQuery<PublicCompany>;

/// <summary>The company profile (BR-ORG-001) for <c>organization.company.view</c>.</summary>
public sealed record CompanyDetails(
    Guid Id,
    string Code,
    string NameAr,
    string NameEn,
    string? Email,
    string? PhoneNumber,
    string? Address,
    string? LogoVersion,
    bool IsActive,
    DateTimeOffset CreatedAt,
    uint Version);

public sealed record GetCompanyQuery : IQuery<CompanyDetails>;

public sealed record UpdateCompanyCommand(
    string NameAr,
    string NameEn,
    string? Email,
    string? PhoneNumber,
    string? Address,
    uint? ExpectedVersion) : ICommand<CompanyDetails>;

/// <summary>A PNG, JPEG or WebP image of at most <see cref="LogoLimits.MaxBytes"/>.</summary>
public sealed record SetCompanyLogoCommand(byte[] Content) : ICommand<CompanyDetails>;

public sealed record RemoveCompanyLogoCommand : ICommand<CompanyDetails>;

/// <summary>Platform administrators only (decision D2); display only in release 1.</summary>
public sealed record SetCompanyStatusCommand(bool IsActive) : ICommand<CompanyDetails>;

/// <summary>The stored logo with a validator for conditional requests.</summary>
public sealed record LogoFile(Stream Content, string ContentType, string Version);

public sealed record GetCompanyLogoQuery : IQuery<LogoFile>;

public static class LogoLimits
{
    public const int MaxBytes = 1024 * 1024;
}
