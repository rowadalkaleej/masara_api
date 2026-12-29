using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The files of a session, by the access rules of its other routes. Each change answers with the session as <c>GET</c> gives it. None of them takes
/// <c>If-Match</c>, because none moves the version of the session.</summary>
internal sealed class IepSessionFileEndpoints : IEndpoint
{
    /// <summary>The largest file, and the form around it.</summary>
    private const long MaxRequestBytes = FileSizeLimits.VideoMaxBytes + 1024 * 1024;

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/sessions/{sessionId:guid}").WithTags("Iep: Sessions").RequireAuthorization();

        g.MapPost("/files", async (Guid sessionId, [FromForm] string? kind, IFormFile? file, HttpContext http,
                ICommandHandler<AddSessionFileCommand, IepSessionRecord> h, CancellationToken ct) =>
            {
                await using Stream? content = file?.OpenReadStream();
                return R.OkWithETag(http, await h.HandleAsync(
                    new AddSessionFileCommand(sessionId, kind, file?.FileName, file?.Length ?? 0, content), ct), s => s.Version);
            })
            .DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes)).WithFormOptions(multipartBodyLengthLimit: MaxRequestBytes)
            .WithName("Iep.AddSessionFile");

        g.MapGet("/files/{fileId:guid}", async (Guid sessionId, Guid fileId, HttpContext http,
                ICommandHandler<OpenSessionFileCommand, IepFileContent> h, CancellationToken ct) =>
                IepFileHttp.Serve(http, await h.HandleAsync(new OpenSessionFileCommand(sessionId, fileId), ct)))
            .WithName("Iep.OpenSessionFile");

        g.MapGet("/files/{fileId:guid}/openings", async (Guid sessionId, Guid fileId,
                IQueryHandler<ListSessionFileOpeningsQuery, IReadOnlyList<IepFileOpeningItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListSessionFileOpeningsQuery(sessionId, fileId), ct)))
            .WithName("Iep.ListSessionFileOpenings");

        g.MapPost("/files/{fileId:guid}/remove", async (Guid sessionId, Guid fileId, [FromBody] ReasonRequest? b, HttpContext http,
                ICommandHandler<RemoveSessionFileCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveSessionFileCommand(sessionId, fileId, b?.Reason), ct), s => s.Version))
            .WithName("Iep.RemoveSessionFile");

        g.MapPut("/files/{fileId:guid}/guardian-view", async (Guid sessionId, Guid fileId, [FromBody] FileGuardianViewRequest b, HttpContext http,
                ICommandHandler<SetSessionFileGuardianViewCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetSessionFileGuardianViewCommand(sessionId, fileId, b.IsShown), ct), s => s.Version))
            .WithName("Iep.SetSessionFileGuardianView");

        g.MapPost("/file-removals/{removalId:guid}/accept", async (Guid sessionId, Guid removalId, HttpContext http,
                ICommandHandler<AcceptSessionFileRemovalCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AcceptSessionFileRemovalCommand(sessionId, removalId), ct), s => s.Version))
            .WithName("Iep.AcceptSessionFileRemoval");

        g.MapPost("/file-removals/{removalId:guid}/reject", async (Guid sessionId, Guid removalId, [FromBody] ReasonRequest b, HttpContext http,
                ICommandHandler<RejectSessionFileRemovalCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RejectSessionFileRemovalCommand(sessionId, removalId, b.Reason), ct), s => s.Version))
            .WithName("Iep.RejectSessionFileRemoval");

        g.MapPost("/required-files", async (Guid sessionId, [FromBody] RequiredFileRequest b, HttpContext http,
                ICommandHandler<RequireSessionFileCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RequireSessionFileCommand(sessionId, b.FileKind), ct), s => s.Version))
            .WithName("Iep.RequireSessionFile");

        g.MapDelete("/required-files/{requiredFileId:guid}", async (Guid sessionId, Guid requiredFileId, HttpContext http,
                ICommandHandler<StopRequiringSessionFileCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new StopRequiringSessionFileCommand(sessionId, requiredFileId), ct), s => s.Version))
            .WithName("Iep.StopRequiringSessionFile");
    }

    /// <param name="Reason">Not needed to remove a file before the session is signed.</param>
    internal sealed record ReasonRequest(string? Reason);

    internal sealed record FileGuardianViewRequest(bool? IsShown);

    internal sealed record RequiredFileRequest(string? FileKind);
}
