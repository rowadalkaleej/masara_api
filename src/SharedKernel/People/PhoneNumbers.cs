namespace SharedKernel.People;

/// <summary>Phone numbers in one stored form, E.164 (<c>+9665XXXXXXXX</c>), so a phone can be a sign-in name
/// (students plan F2). Saudi local forms (<c>05…</c>, <c>5…</c>, <c>9665…</c>, <c>009665…</c>) become <c>+966…</c>;
/// other numbers must already carry their country code (<c>+</c> or <c>00</c>).</summary>
public static class PhoneNumbers
{
    public const int MaxLength = 16;

    /// <summary>The E.164 form, or null when <paramref name="value"/> is not a phone number.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        bool plus = trimmed.StartsWith('+');
        string digits = new([.. trimmed.Where(char.IsAsciiDigit)]);
        if (trimmed.Any(c => !char.IsAsciiDigit(c) && c is not ('+' or ' ' or '-' or '(' or ')')) || digits.Length == 0)
        {
            return null;
        }

        if (!plus && digits.StartsWith("00", StringComparison.Ordinal))
        {
            digits = digits[2..];
            plus = true;
        }

        if (!plus)
        {
            if (digits.Length == 10 && digits.StartsWith("05", StringComparison.Ordinal))
            {
                digits = "966" + digits[1..];
            }
            else if (digits.Length == 9 && digits.StartsWith('5'))
            {
                digits = "966" + digits;
            }
            else if (!(digits.Length == 12 && digits.StartsWith("9665", StringComparison.Ordinal)))
            {
                return null;
            }
        }

        if (digits.StartsWith("966", StringComparison.Ordinal) && digits.Length != 12)
        {
            return null;
        }

        return digits.Length is >= 8 and <= 15 ? "+" + digits : null;
    }

    /// <summary>For logs and screens that must not show the whole number: <c>+9665******34</c>.</summary>
    public static string Mask(string? e164) => e164 is { Length: > 6 }
        ? e164[..5] + new string('*', e164.Length - 7) + e164[^2..]
        : "***";
}
