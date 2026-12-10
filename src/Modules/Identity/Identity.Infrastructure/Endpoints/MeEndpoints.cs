using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Identity.Contracts;
using Identity.Contracts.Me;
using Identity.Contracts.Users;
using Identity.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Identity.Infrastructure.Endpoints;

/// <summary>The signed-in user's own data: profile, image and sessions (BR-IAM-001 self-service). Any
/// authenticated user, on purpose: everyone may manage their own profile.</summary>
internal sealed class MeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/identity/me").WithTags("Identity: me").RequireAuthorization();

        group.MapGet("/", async (IQueryHandler<GetMeQuery, MeResponse> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new GetMeQuery(), ct)))
            .WithName("Identity.GetMe");

        group.MapPut("/", async ([FromBody] UpdateMeRequest body, ICommandHandler<UpdateMeCommand, MeResponse> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new UpdateMeCommand(body.FullName ?? string.Empty, body.PhoneNumber, body.PreferredLanguage, body.FullNameEn), ct)))
            .WithName("Identity.UpdateMe");

        group.MapGet("/image", async (HttpContext http, IQueryHandler<GetMyImageQuery, ProfileImage> h, CancellationToken ct) =>
            {
                Result<ProfileImage> result = await h.HandleAsync(new GetMyImageQuery(), ct);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                http.Response.Headers.CacheControl = "private, no-cache";
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return TypedResults.Stream(result.Value!.Content, result.Value.ContentType);
            })
            .WithName("Identity.GetMyImage");

        group.MapPost("/image", SetImageAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(SetMyImageCommand.MaxBytes + 64 * 1024))
            .WithName("Identity.SetMyImage");

        group.MapDelete("/image", async (ICommandHandler<RemoveMyImageCommand, MeResponse> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new RemoveMyImageCommand(), ct)))
            .WithName("Identity.RemoveMyImage");

        group.MapGet("/contact", async (IQueryHandler<GetMyContactQuery, MyContact> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new GetMyContactQuery(), ct)))
            .RequirePermission(IdentityPermissions.MyContactUpdate)
            .WithName("Identity.GetMyContact");

        group.MapPut("/contact", async ([FromBody] UpdateMyContactCommand body, ICommandHandler<UpdateMyContactCommand, MyContact> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(body, ct)))
            .RequirePermission(IdentityPermissions.MyContactUpdate)
            .WithName("Identity.UpdateMyContact");

        group.MapPost("/phone/code", async ([FromBody] PhoneCodeRequest body, ICommandHandler<RequestPhoneChangeCodeCommand> h, CancellationToken ct) =>
            {
                Result result = await h.HandleAsync(new RequestPhoneChangeCodeCommand(body.Phone ?? string.Empty), ct);
                return result.IsSuccess ? TypedResults.Accepted((string?)null) : result.ToProblem();
            })
            .RequirePermission(IdentityPermissions.MyContactUpdate).WithName("Identity.RequestPhoneChangeCode");

        group.MapPut("/phone", async ([FromBody] PhoneCodeRequest body, ICommandHandler<ChangeMyPhoneCommand, MyContact> h, CancellationToken ct) =>
            {
                Result<MyContact> result = await h.HandleAsync(new ChangeMyPhoneCommand(body.Phone ?? string.Empty, body.Code ?? string.Empty), ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
            })
            .RequirePermission(IdentityPermissions.MyContactUpdate).WithName("Identity.ChangeMyPhone");

        group.MapGet("/sessions", async (IQueryHandler<ListMySessionsQuery, IReadOnlyList<SessionItem>> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new ListMySessionsQuery(), ct)))
            .WithName("Identity.ListMySessions");

        group.MapDelete("/sessions/{sessionId:guid}", async (Guid sessionId, ICommandHandler<RevokeMySessionCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new RevokeMySessionCommand(sessionId), ct)))
            .WithName("Identity.RevokeMySession");
    }

    internal sealed record UpdateMeRequest(string? FullName, string? PhoneNumber, string? PreferredLanguage, string? FullNameEn);

    /// <summary>Multipart form with one file field named <c>file</c>.</summary>
    private static async Task<IResult> SetImageAsync(
        IFormFile? file,
        [FromServices] ICommandHandler<SetMyImageCommand, MeResponse> handler,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return Result.Failure(IdentityErrors.ImageType).ToProblem();
        }

        if (file.Length > SetMyImageCommand.MaxBytes)
        {
            return Result.Failure(IdentityErrors.ImageTooLarge).ToProblem();
        }

        using MemoryStream buffer = new((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        return EndpointResults.Ok(await handler.HandleAsync(new SetMyImageCommand(buffer.ToArray()), ct));
    }

    internal sealed record PhoneCodeRequest(string? Phone, string? Code);
}
