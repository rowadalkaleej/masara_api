using SharedKernel;

namespace Configuration.Domain;

/// <summary>Configuration's stable error codes; the web app translates each one.</summary>
internal static class ConfigurationErrors
{
    public static readonly Error SettingNotFound =
        Error.NotFound("configuration.settings.not_found", "The setting was not found.");

    public static readonly Error NotOverridable =
        Error.Conflict("configuration.settings.not_overridable", "This setting cannot be set at this level.");

    public static readonly Error Restricted =
        Error.Forbidden("configuration.settings.restricted", "This setting can only be changed at a higher level.");

    public static readonly Error GuardianPortalNotClosed =
        Error.Conflict("configuration.guardian_portal.not_closed", "The Guardian portal is open, so there is no note to change.");

    public static readonly Error OrganizationWideOnly =
        Error.Forbidden("configuration.settings.organization_wide_only", "Global settings need organization-wide access.");

    public static readonly Error InvalidType =
        Error.BadRequest("configuration.value.invalid_type", "The value has the wrong type.");

    public static readonly Error Required =
        Error.BadRequest("configuration.value.required", "A value is required.");

    public static Error OutOfRange(decimal? min, decimal? max) =>
        Error.BadRequest("configuration.value.out_of_range", "The value is out of range.")
            .WithExtension("min", min).WithExtension("max", max);

    public static Error NotAllowed(IReadOnlyList<string> allowed) =>
        Error.BadRequest("configuration.value.not_allowed", "The value is not one of the allowed values.")
            .WithExtension("allowed", allowed);

    public static Error TooLong(int max) =>
        Error.BadRequest("configuration.value.too_long", "The value is too long.").WithExtension("max", max);

    public static Error Dependency(string key, string rule) =>
        Error.BadRequest("configuration.value.dependency", "The value conflicts with another setting.")
            .WithExtension("key", key).WithExtension("rule", rule);
}
