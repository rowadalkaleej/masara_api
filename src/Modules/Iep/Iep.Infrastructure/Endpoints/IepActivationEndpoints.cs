using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Iep.Infrastructure.Endpoints;

/// <summary>Activating an IEP, what the guardian sees of it, and the team meeting, by the access rules of the other routes of the IEP. None of
/// these is for guardians.</summary>
internal sealed class IepActivationEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/ieps/{id:guid}").WithTags("Iep: Activation").RequireAuthorization();

        g.MapGet("/activation", async (Guid id, IQueryHandler<GetIepActivationQuery, IepActivation> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetIepActivationQuery(id), ct)))
            .WithName("Iep.GetIepActivation");

        g.MapPost("/activate", async (Guid id, [FromBody] ActivateRequest b, HttpContext http, ICommandHandler<ActivateIepCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ActivateIepCommand(id, b.EndDate, b.GuardianSees, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ActivateIep");

        g.MapPut("/guardian-view", async (Guid id, [FromBody] GuardianViewRequest b, HttpContext http, ICommandHandler<ChangeGuardianViewCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeGuardianViewCommand(id, b.GuardianSees, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeGuardianView");

        g.MapPut("/guardian-view/cancelled", async (Guid id, [FromBody] ShowCancelledRequest b, HttpContext http,
                ICommandHandler<ShowCancelledIepCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ShowCancelledIepCommand(id, b.IsShown, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ShowCancelledIep");

        MapTeamMeeting(g.MapGroup("/team-meeting"));
    }

    private static void MapTeamMeeting(RouteGroupBuilder g)
    {
        g.MapPut("/", async (Guid id, [FromBody] TeamMeetingRequest b, HttpContext http, ICommandHandler<RecordTeamMeetingCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RecordTeamMeetingCommand(id, b.HeldOn, b.Attendees, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RecordTeamMeeting");

        g.MapPut("/signed-copy", AttachMeetingCopyAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(AttachMeetingCopyCommand.MaxBytes + 1024 * 1024))
            .WithName("Iep.AttachMeetingCopy");

        g.MapGet("/signed-copies/{copyId:guid}/file", async (Guid id, Guid copyId, HttpContext http,
                ICommandHandler<OpenMeetingCopyCommand, MeetingCopyFile> h, CancellationToken ct) =>
            {
                Result<MeetingCopyFile> result = await h.HandleAsync(new OpenMeetingCopyCommand(id, copyId), ct);
                return result.IsSuccess
                    ? UploadHttp.PrivateFile(http, result.Value!.Content, result.Value.ContentType, result.Value.FileName) : result.ToProblem();
            })
            .WithName("Iep.OpenMeetingCopy");

        g.MapGet("/signed-copies/{copyId:guid}/openings", async (Guid id, Guid copyId,
                IQueryHandler<ListMeetingCopyOpeningsQuery, IReadOnlyList<MeetingCopyOpeningItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMeetingCopyOpeningsQuery(id, copyId), ct)))
            .WithName("Iep.ListMeetingCopyOpenings");
    }

    /// <summary>Multipart form: a file field <c>file</c>.</summary>
    private static async Task<IResult> AttachMeetingCopyAsync(
        Guid id, HttpContext http, IFormFile? file, [FromServices] ICommandHandler<AttachMeetingCopyCommand, IepItem> handler, CancellationToken ct)
    {
        if (file?.Length > AttachMeetingCopyCommand.MaxBytes)
        {
            return Result.Failure(IepErrors.MeetingCopyTooLarge).ToProblem();
        }

        byte[] content = await UploadHttp.ReadAsync(file, ct);
        return R.OkWithETag(
            http, await handler.HandleAsync(new AttachMeetingCopyCommand(id, file?.FileName, content, IfMatch.Read(http.Request)), ct), i => i.Version);
    }

    internal sealed record ActivateRequest(DateOnly? EndDate, IReadOnlyList<string>? GuardianSees);

    internal sealed record GuardianViewRequest(IReadOnlyList<string>? GuardianSees);

    internal sealed record ShowCancelledRequest(bool? IsShown);

    internal sealed record TeamMeetingRequest(DateOnly? HeldOn, string? Attendees);
}
