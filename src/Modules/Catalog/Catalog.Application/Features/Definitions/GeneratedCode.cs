using System.Security.Cryptography;

namespace Catalog.Application.Features.Definitions;

/// <summary>The code of an entry nobody typed one for: a prefix that says where it comes from, and characters that are short
/// enough to show and to read out.</summary>
internal static class GeneratedCode
{
    /// <summary>From a checklist, by hand or from a file.</summary>
    public const string Checklist = "CL-";

    /// <summary>From an own text.</summary>
    public const string OwnText = "OWN-";

    public const int Length = 10;

    /// <summary>Without I, L and O, which look like 1 and 0.</summary>
    private const string Characters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string New(string prefix) => prefix + RandomNumberGenerator.GetString(Characters, Length);

    /// <summary>The same code each time for the same ids, so that the entry made from them is found again.</summary>
    public static string For(string prefix, params ReadOnlySpan<Guid> ids)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (Guid id in ids)
        {
            hash.AppendData(id.ToByteArray());
        }

        return prefix + string.Concat(hash.GetHashAndReset().Take(Length).Select(b => Characters[b % Characters.Length]));
    }
}
