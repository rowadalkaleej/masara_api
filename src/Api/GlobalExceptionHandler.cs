using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Api;

/// <summary>Last-resort net; command/query handlers are expected to catch their own exceptions and return a
/// <c>Result</c> failure (see the doc comment on <c>ICommandHandler</c>).</summary>
internal sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        logger.LogError(exception, "An unhandled exception occurred");

        // BadHttpRequestException (for example a body over the size limit) is raised by the framework
        // before any handler runs and already carries the correct status (413, 400, ...). Keep it;
        // everything else maps to 500.
        int statusCode = exception is Microsoft.AspNetCore.Http.BadHttpRequestException badHttpRequest
            ? badHttpRequest.StatusCode
            : StatusCodes.Status500InternalServerError;

        httpContext.Response.StatusCode = statusCode;

        await httpContext.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Status = statusCode,
                Title = statusCode == StatusCodes.Status500InternalServerError ? "Server Error" : "Bad Request",
                Type = "https://tools.ietf.org/html/rfc7231#section-6.6.1",
            },
            cancellationToken);

        return true;
    }
}
