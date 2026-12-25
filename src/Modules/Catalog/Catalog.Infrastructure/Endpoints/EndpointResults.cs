using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Http;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

internal static class EndpointResults
{
    public static IResult Ok<T>(Result<T> result) =>
        result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    public static IResult NoContent(Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
}
