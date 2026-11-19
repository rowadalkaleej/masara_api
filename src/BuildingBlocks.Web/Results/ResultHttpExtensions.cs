using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using SharedKernel;

namespace BuildingBlocks.Web.Results;

/// <summary>
/// Moved here from <c>Api/Results</c> at G1-07 — every module's endpoints need to turn a
/// <see cref="Result"/>/<see cref="Result{TValue}"/> into an <see cref="IResult"/>, not just the
/// composition root's own ad hoc routes, and a module's <c>*.Infrastructure</c> project cannot
/// reference <c>Api</c> (the composition root depends on modules, never the reverse). Originally ported
/// from <c>../backend/API/Infrastructure/CustomResults.cs</c> and
/// <c>../backend/API/Extensions/ResultExtensions.cs</c>, with the reflection hop the backend's
/// <c>CustomResults</c> used to attach the <c>errors</c> extension removed — <c>Results.Problem</c>
/// already takes an <c>extensions</c> dictionary directly.
/// </summary>
public static class ResultHttpExtensions
{
    public static TOut Match<TOut>(this Result result, Func<TOut> onSuccess, Func<Result, TOut> onFailure) =>
        result.IsSuccess ? onSuccess() : onFailure(result);

    public static TOut Match<TIn, TOut>(
        this Result<TIn> result, Func<TIn, TOut> onSuccess, Func<Result<TIn>, TOut> onFailure) =>
        result.IsSuccess ? onSuccess(result.Value!) : onFailure(result);

    /// <summary>
    /// RFC 9457 Problem Details with the stable <c>code</c> the web app translates, plus <c>errors</c>
    /// (<c>field</c>, <c>code</c>, <c>detail</c>) for validation failures. <c>traceId</c> is added by the
    /// host's problem-details service. Shape documented in the API conventions ("Errors").
    /// </summary>
    public static IResult ToProblem(this Result result)
    {
        if (result.IsSuccess)
        {
            throw new InvalidOperationException("Cannot convert a successful result to a problem.");
        }

        Error error = result.Error;
        int status = error.Status ?? StatusCodes.Status400BadRequest;
        Dictionary<string, object?> extensions = new() { ["code"] = error.Code };
        foreach ((string name, object? value) in error.Extensions ?? new Dictionary<string, object?>())
        {
            extensions.TryAdd(name, value);
        }

        if (error is ValidationError validationError)
        {
            extensions["errors"] = validationError.Errors
                .Select(static e => new { field = e.Field, code = e.Code, detail = e.Detail })
                .ToList();
        }

        return Microsoft.AspNetCore.Http.Results.Problem(
            statusCode: status,
            title: ReasonPhrases.GetReasonPhrase(status),
            detail: error.Description,
            type: ErrorTypeBaseUri + error.Code,
            extensions: extensions);
    }

    public const string ErrorTypeBaseUri = "https://masara.app/errors/";
}
