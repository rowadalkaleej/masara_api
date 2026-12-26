using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Diagnosis.Contracts.Referrals;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>Referrals. The routes need a sign-in only: the handlers check the caller against the student's own branch
/// and answer 404 outside it, as the student routes do.</summary>
internal sealed class ReferralEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis/referrals").WithTags("Diagnosis: referrals").RequireAuthorization();

        g.MapPost("/", async ([FromBody] SendRequest body, ICommandHandler<SendReferralCommand, ReferralItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new SendReferralCommand(body.StudentId ?? Guid.Empty, body.Report), ct), r => $"/api/v1/diagnosis/referrals/{r.Id}"))
            .WithName("Diagnosis.SendReferral");

        g.MapGet("/", async ([FromQuery] string? state, [FromQuery] Guid? branchId, [FromQuery] Guid? studentId, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListReferralsQuery, PageResponse<ReferralItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListReferralsQuery(state, branchId, studentId, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Diagnosis.ListReferrals");

        g.MapGet("/mine", async ([FromQuery] string? state, [FromQuery] Guid? studentId, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListMyReferralsQuery, PageResponse<ReferralItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMyReferralsQuery(state, studentId, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Diagnosis.ListMyReferrals");

        g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetReferralQuery, ReferralItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetReferralQuery(id), ct)))
            .WithName("Diagnosis.GetReferral");

        g.MapPost("/{id:guid}/accept", async (Guid id, [FromBody] AcceptRequest? body, ICommandHandler<AcceptReferralCommand, ReferralItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new AcceptReferralCommand(id, body?.UseNewVersionOf), ct)))
            .WithName("Diagnosis.AcceptReferral");

        g.MapPost("/{id:guid}/decline", async (Guid id, [FromBody] DeclineRequest body, ICommandHandler<DeclineReferralCommand, ReferralItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new DeclineReferralCommand(id, body.Reason), ct)))
            .WithName("Diagnosis.DeclineReferral");
    }

    internal sealed record SendRequest(Guid? StudentId, string? Report);

    internal sealed record AcceptRequest(IReadOnlyList<Guid>? UseNewVersionOf);

    internal sealed record DeclineRequest(string? Reason);
}

internal static class R
{
    public static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    public static IResult Created<T>(Result<T> result, Func<T, string> location) =>
        result.IsSuccess ? TypedResults.Created(location(result.Value!), result.Value) : result.ToProblem();

    public static IResult OkWithETag<T>(HttpContext http, Result<T> result, Func<T, uint> version)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, version(result.Value!));
        }

        return Ok(result);
    }

    public static IResult CreatedWithETag<T>(HttpContext http, Result<T> result, Func<T, uint> version, Func<T, string> location)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, version(result.Value!));
        }

        return Created(result, location);
    }

    /// <summary>An uploaded file served to the one who may open it, never kept by a cache on the way.</summary>
    public static IResult PrivateFile(HttpContext http, Stream content, string contentType, string fileName)
    {
        http.Response.Headers.CacheControl = "private, no-cache";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.Stream(content, contentType, fileName);
    }

    /// <summary>The bytes of an uploaded file, none when there is no file. Its size was checked before.</summary>
    public static async Task<byte[]> ReadAsync(IFormFile? file, CancellationToken ct)
    {
        byte[] content = new byte[file?.Length ?? 0];
        if (file is not null)
        {
            await using Stream stream = file.OpenReadStream();
            await stream.ReadExactlyAsync(content, ct);
        }

        return content;
    }
}
