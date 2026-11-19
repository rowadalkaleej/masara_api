namespace SharedKernel;

public record Error
{
    public Error(string Code, string Description, int? Status)
    {
        this.Code = Code;
        this.Description = Description;
        this.Status = Status;
    }

    public string Code { get; }
    public string Description { get; }
    public int? Status { get; }

    /// <summary>Extra machine-readable members for the Problem Details body (for example
    /// <c>retryAfterSeconds</c> on <c>auth.locked_out</c>). Never secrets or personal data.</summary>
    public IReadOnlyDictionary<string, object?>? Extensions { get; init; }

    public Error WithExtension(string name, object? value) =>
        this with
        {
            Extensions = new Dictionary<string, object?>(Extensions ?? new Dictionary<string, object?>(), StringComparer.Ordinal)
            {
                [name] = value,
            },
        };
    public static Error None
        => new(string.Empty, string.Empty, null);

    public static Error BadRequest(string Code, string Description)
        => new(Code, Description, 400);

    public static Error NotFound(string Code, string Description)
        => new(Code, Description, 404);

    public static Error Conflict(string Code, string Description)
        => new(Code, Description, 409);

    public static Error Unauthorized(string Code, string Description)
        => new(Code, Description, 401);

    public static Error Forbidden(string Code, string Description)
        => new(Code, Description, 403);

    public static Error FromException(string Code, string Description)
        => new(Code, Description, 500);

    public static Error Unexpected(string Description)
        => new("common.unexpected", Description, 500);
    public override string ToString()
        => $"The Code Is: {Code}, With Message: {Description}, and the status code is: {Status}";
}
/// <summary>One invalid field: <c>Field</c> is the camelCase request property, <c>Code</c> a stable
/// lowercase dotted code the web app translates (<c>validation.required</c>), <c>Detail</c> a fallback
/// message.</summary>
public sealed record FieldError(string Field, string Code, string Detail);

/// <summary>400 <c>validation.failed</c> carrying every failed field (see the API conventions' error
/// shape).</summary>
public sealed record ValidationError : Error
{
    public const string ValidationFailedCode = "validation.failed";

    public ValidationError(IReadOnlyList<FieldError> errors)
        : base(ValidationFailedCode, "One or more validation errors occurred.", 400) =>
        Errors = errors;

    public IReadOnlyList<FieldError> Errors { get; }
}
