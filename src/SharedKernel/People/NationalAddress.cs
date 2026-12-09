namespace SharedKernel.People;

/// <summary>
/// The Saudi national address (العنوان الوطني, students plan S8): building number (4 digits), street, district,
/// city, postal code (5 digits), additional number (4 digits), and the optional short address (8 characters:
/// 4 letters and 4 digits) and unit number. Every part is optional; <see cref="Empty"/> is "no address".
/// </summary>
public sealed record NationalAddress(
    string? BuildingNumber = null,
    string? Street = null,
    string? District = null,
    string? City = null,
    string? PostalCode = null,
    string? AdditionalNumber = null,
    string? ShortCode = null,
    string? UnitNumber = null)
{
    public const int NameMaxLength = 100;

    public static NationalAddress Empty { get; } = new();

    /// <summary>Trims every part, turns blanks into null and upper-cases the short code.</summary>
    public NationalAddress Clean() => new(
        Trim(BuildingNumber), Trim(Street), Trim(District), Trim(City), Trim(PostalCode),
        Trim(AdditionalNumber), Trim(ShortCode)?.ToUpperInvariant(), Trim(UnitNumber));

    /// <summary>Null when every part has the right shape, else the name of the first wrong part.</summary>
    public string? FirstInvalidPart()
    {
        NationalAddress a = Clean();
        return !Digits(a.BuildingNumber, 4) ? nameof(BuildingNumber)
            : !Digits(a.PostalCode, 5) ? nameof(PostalCode)
            : !Digits(a.AdditionalNumber, 4) ? nameof(AdditionalNumber)
            : a.ShortCode is { } s && !(s.Length == 8 && s[..4].All(char.IsAsciiLetter) && s[4..].All(char.IsAsciiDigit)) ? nameof(ShortCode)
            : a.UnitNumber is { Length: > 10 } ? nameof(UnitNumber)
            : new[] { a.Street, a.District, a.City }.Any(p => p is { Length: > NameMaxLength }) ? nameof(Street)
            : null;
    }

    private static bool Digits(string? value, int length) => value is null || value.Length == length && value.All(char.IsAsciiDigit);

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
