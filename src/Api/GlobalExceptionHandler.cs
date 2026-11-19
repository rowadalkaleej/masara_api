using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace Api;

/// <summary>Last-resort net; command/query handlers are expected to catch their own exceptions and return a
/// <c>Result</c> failure (see the doc comment on <c>ICommandHandler</c>).</summary>
internal sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // Two writers raced past the version check: the same answer as a stale If-Match.
        if (exception is Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            await SharedKernel.Result.Failure(BuildingBlocks.Concurrency.ConcurrencyErrors.Conflict).ToProblem().ExecuteAsync(httpContext);
            return true;
        }

        logger.LogError(exception, "An unhandled exception occurred");

        // BadHttpRequestException (for example a body over the size limit) is raised by the framework
        // before any handler runs and already carries the correct status (413, 400, ...). Keep it;
        // everything else maps to 500.
        int statusCode = exception is Microsoft.AspNetCore.Http.BadHttpRequestException badHttpRequest
            ? badHttpRequest.StatusCode
            : StatusCodes.Status500InternalServerError;

        httpContext.Response.StatusCode = statusCode;

        string code = statusCode == StatusCodes.Status500InternalServerError ? "common.unexpected" : "common.bad_request";
        ProblemDetails problem = new()
        {
            Status = statusCode,
            Title = ReasonPhrases.GetReasonPhrase(statusCode),
            Type = ResultHttpExtensions.ErrorTypeBaseUri + code,
            Extensions = { ["code"] = code },
        };

        // Through the problem-details service so the body gets the same traceId as every other error.
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }
}
