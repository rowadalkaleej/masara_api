using System.Security.Cryptography;
using Configuration.Contracts.Settings;
using Identity.Contracts;
using Identity.Domain.Users;
using Microsoft.AspNetCore.Identity;

namespace Identity.Infrastructure.Users;

/// <summary>The password policy: ASP.NET Core Identity's character rules plus the configured minimum
/// length (<c>security.password.minLength</c>). Returns the failed rule codes, empty when the password passes.</summary>
internal sealed class PasswordPolicy(UserManager<ApplicationUser> users, ISettingsReader settings)
{
    public async Task<IReadOnlyList<string>> CheckAsync(ApplicationUser user, string password, CancellationToken ct)
    {
        List<string> failures = [];
        int minLength = await settings.GetEffectiveAsync<int>(IdentitySettings.PasswordMinLength, SettingScope.Global, ct);
        if (password.Length < minLength)
        {
            failures.Add("PasswordTooShort");
        }

        foreach (IPasswordValidator<ApplicationUser> validator in users.PasswordValidators)
        {
            IdentityResult result = await validator.ValidateAsync(users, user, password);
            failures.AddRange(result.Errors.Select(e => e.Code));
        }

        return [.. failures.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>16 characters with every class the policy asks for.</summary>
    public static string GenerateTemporary()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@#$%*?";
        const string all = upper + lower + digits + symbols;
        char[] chars =
        [
            upper[RandomNumberGenerator.GetInt32(upper.Length)],
            lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)],
            symbols[RandomNumberGenerator.GetInt32(symbols.Length)],
            .. Enumerable.Range(0, 12).Select(_ => all[RandomNumberGenerator.GetInt32(all.Length)]),
        ];
        RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }
}
