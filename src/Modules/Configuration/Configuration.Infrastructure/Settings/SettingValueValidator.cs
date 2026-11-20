using System.Net.Mail;
using System.Text.Json;
using Configuration.Contracts.Settings;
using Configuration.Domain;
using SharedKernel;

namespace Configuration.Infrastructure.Settings;

/// <summary>BR-CFG-007: the type, then the constraints, of one value. Dependency rules between settings are
/// checked separately, over the effective values the change would produce.</summary>
internal static class SettingValueValidator
{
    public static Error? Validate(CatalogEntry entry, JsonElement value)
    {
        SettingDefinitionSpec spec = entry.Spec;
        if (value.ValueKind == JsonValueKind.Null)
        {
            return entry.IsRequired ? ConfigurationErrors.Required : null;
        }

        switch (spec.ValueType)
        {
            case SettingValueType.Integer:
                return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long whole)
                    ? Range(spec, whole)
                    : ConfigurationErrors.InvalidType;
            case SettingValueType.Decimal:
                return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out decimal number)
                    ? Range(spec, number)
                    : ConfigurationErrors.InvalidType;
            case SettingValueType.Boolean:
                return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? null : ConfigurationErrors.InvalidType;
            case SettingValueType.Json:
                return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            return ConfigurationErrors.InvalidType;
        }

        string text = value.GetString()!;
        if (text.Length == 0 || text.Trim().Length != text.Length)
        {
            return text.Trim().Length == 0 && entry.IsRequired ? ConfigurationErrors.Required : ConfigurationErrors.InvalidType;
        }

        if (spec.MaxLength is { } maxLength && text.Length > maxLength)
        {
            return ConfigurationErrors.TooLong(maxLength);
        }

        if (spec.AllowedValues is { } allowed && !allowed.Contains(text, StringComparer.Ordinal))
        {
            return ConfigurationErrors.NotAllowed(allowed);
        }

        return spec.ValueType switch
        {
            SettingValueType.Email => IsEmail(text) ? null : ConfigurationErrors.InvalidType,
            SettingValueType.TimeZone => IsTimeZone(text) ? null : ConfigurationErrors.InvalidType,
            SettingValueType.Url => Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps
                ? null
                : ConfigurationErrors.InvalidType,
            _ => null,
        };
    }

    private static Error? Range(SettingDefinitionSpec spec, decimal value) =>
        spec.Min is { } min && value < min || spec.Max is { } max && value > max
            ? ConfigurationErrors.OutOfRange(spec.Min, spec.Max)
            : null;

    private static bool IsEmail(string text) =>
        MailAddress.TryCreate(text, out MailAddress? address) && address.Address == text && address.Host.Contains('.', StringComparison.Ordinal);

    /// <summary>IANA ids only ("Asia/Riyadh"), the form the browser's <c>Intl</c> understands.</summary>
    private static bool IsTimeZone(string text) =>
        text.Contains('/', StringComparison.Ordinal) || text == "UTC"
            ? TimeZoneInfo.TryFindSystemTimeZoneById(text, out _)
            : false;
}
