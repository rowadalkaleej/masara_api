using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Http;
using Organization.Contracts.Companies;
using SharedKernel;

namespace Organization.Infrastructure.Endpoints;

internal static class EndpointResults
{
    public static IResult Ok<T>(Result<T> result) =>
        result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    public static IResult NoContent(Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();

    public static IResult OkWithETag<T>(HttpContext http, Result<T> result, Func<T, uint> version)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, version(result.Value!));
        }

        return Ok(result);
    }

    /// <summary>A stored image: conditional GET by version, cached for <paramref name="maxAgeSeconds"/>.</summary>
    public static IResult Image(HttpContext http, Result<LogoFile> result, string cacheScope, int maxAgeSeconds)
    {
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        LogoFile file = result.Value!;
        string etag = $"\"{file.Version}\"";
        http.Response.Headers.CacheControl = $"{cacheScope}, max-age={maxAgeSeconds}";
        http.Response.Headers.ETag = etag;
        if (http.Request.Headers.IfNoneMatch.ToString().Split(',').Any(v => v.Trim() == etag))
        {
            file.Content.Dispose();
            return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        }

        return TypedResults.Stream(file.Content, file.ContentType);
    }

    /// <summary>Reads one multipart <c>file</c> field, refusing an empty or oversized upload before buffering.</summary>
    public static async Task<Result<byte[]>> ReadImageAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return Result.Failure<byte[]>(Domain.OrganizationErrors.FileType);
        }

        if (file.Length > LogoLimits.MaxBytes)
        {
            return Result.Failure<byte[]>(Domain.OrganizationErrors.FileTooLarge);
        }

        using MemoryStream buffer = new((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    public static bool? Status(string? status) => status?.ToLowerInvariant() switch
    {
        "active" => true,
        "inactive" => false,
        _ => null,
    };
}
