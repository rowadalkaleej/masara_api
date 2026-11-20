using SharedKernel;

namespace Organization.Domain;

/// <summary>Organization's stable error codes; the web app translates each one.</summary>
internal static class OrganizationErrors
{
    public static readonly Error CompanyNotFound =
        Error.NotFound("organization.company.not_found", "The company was not found.");

    public static readonly Error LogoNotFound =
        Error.NotFound("organization.files.not_found", "There is no logo.");

    public static readonly Error FileType =
        Error.BadRequest("organization.files.unsupported_type", "Upload a PNG, JPEG or WebP image.");

    public static readonly Error FileTooLarge =
        Error.BadRequest("organization.files.too_large", "The image is larger than 1 MB.");
}
