namespace BuildingBlocks.Validation;

/// <summary>
/// Maps FluentValidation's built-in error codes (<c>NotEmptyValidator</c>, …) to the API's stable,
/// lowercase dotted codes, so the web app can translate a validation failure by code. A rule that sets
/// its own code with <c>WithErrorCode("organization.branch.code_format")</c> keeps it unchanged.
/// </summary>
public static class ValidationErrorCodes
{
    public const string Required = "validation.required";
    public const string MaxLength = "validation.max_length";
    public const string MinLength = "validation.min_length";
    public const string Length = "validation.length";
    public const string Email = "validation.email";
    public const string Range = "validation.range";
    public const string Invalid = "validation.invalid";

    public static string ToCode(string? fluentValidationCode) => fluentValidationCode switch
    {
        null or "" => Invalid,
        "NotEmptyValidator" or "NotNullValidator" => Required,
        "MaximumLengthValidator" => MaxLength,
        "MinimumLengthValidator" => MinLength,
        "LengthValidator" or "ExactLengthValidator" => Length,
        "EmailValidator" => Email,
        "InclusiveBetweenValidator" or "ExclusiveBetweenValidator" or "GreaterThanValidator"
            or "GreaterThanOrEqualValidator" or "LessThanValidator" or "LessThanOrEqualValidator" => Range,
        _ when fluentValidationCode.Contains('.', StringComparison.Ordinal) => fluentValidationCode,
        _ => Invalid,
    };

    /// <summary><c>Address.City</c> → <c>address.city</c>; <c>Items[0].Name</c> → <c>items[0].name</c>.</summary>
    public static string ToFieldName(string propertyName) =>
        string.Join('.', propertyName.Split('.').Select(static part =>
            part.Length == 0 ? part : char.ToLowerInvariant(part[0]) + part[1..]));
}
