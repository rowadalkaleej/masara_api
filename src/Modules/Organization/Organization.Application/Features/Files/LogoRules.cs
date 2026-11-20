using System.Security.Cryptography;
using System.Text;
using BuildingBlocks.Files;
using Organization.Contracts.Companies;
using Organization.Domain;
using SharedKernel;

namespace Organization.Application.Features.Files;

/// <summary>Shared by company and branch logos: type and size checks, and the public version of a key.</summary>
internal static class LogoRules
{
    /// <summary>The sniffed content type, or the error to return.</summary>
    public static Result<string> Check(byte[] content)
    {
        if (content.Length > LogoLimits.MaxBytes)
        {
            return Result.Failure<string>(OrganizationErrors.FileTooLarge);
        }

        return ImageContentSniffer.Detect(content.AsSpan(0, Math.Min(content.Length, ImageContentSniffer.HeaderLength))) is { } type
            ? type
            : Result.Failure<string>(OrganizationErrors.FileType);
    }

    /// <summary>A short, stable token for a storage key: changes whenever the file does, reveals nothing
    /// about where it is stored.</summary>
    public static string? VersionOf(string? key) =>
        key is null ? null : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
}
