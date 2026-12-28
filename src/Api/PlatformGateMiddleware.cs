using BuildingBlocks;
using BuildingBlocks.Web.Results;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using SharedKernel;

namespace Api;

/// <summary>While the <see cref="PlatformGate"/> is closed, every request but the health check is answered with 503 <c>platform.closed</c>.</summary>
internal sealed class PlatformGateMiddleware(RequestDelegate next, PlatformGate gate)
{
    public const string HealthPath = "/health";

    private static readonly Error Closed = new("platform.closed", "The platform is closed for the moment. Try again later.", StatusCodes.Status503ServiceUnavailable);

    public Task InvokeAsync(HttpContext context) =>
        gate.IsOpen || context.Request.Path == HealthPath ? next(context) : Result.Failure(Closed).ToProblem().ExecuteAsync(context);
}

/// <summary>A closed platform is alive, and a restart would only begin its work again. So it is degraded, which answers 200, and the text says why.</summary>
internal sealed class PlatformGateHealthCheck(PlatformGate gate) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(gate.ClosedBecause is { } because ? HealthCheckResult.Degraded($"The platform is closed. {because}") : HealthCheckResult.Healthy());

    /// <summary>The status, and under it what the checks say.</summary>
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(string.Join('\n', report.Entries.Values.Select(e => e.Description).OfType<string>().Prepend(report.Status.ToString())));
    }
}
