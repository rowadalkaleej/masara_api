using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Http;
using SharedKernel;

namespace Identity.Infrastructure.Endpoints;

internal static class EndpointResults
{
    public static IResult Ok<T>(Result<T> result) =>
        result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    public static IResult NoContent(Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();

    public static bool? Status(string? status) => status?.ToLowerInvariant() switch
    {
        "active" => true,
        "inactive" => false,
        _ => null,
    };
}
