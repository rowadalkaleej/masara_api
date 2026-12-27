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

/// <summary>The accommodations, the placement, the session forms and the class timetable of an IEP, by the access rules of the other
/// routes of the IEP.</summary>
internal sealed class IepSupportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/ieps/{id:guid}").WithTags("Iep: Accommodations, placement and session forms").RequireAuthorization();

        g.MapPut("/placement", async (Guid id, [FromBody] PlacementRequest b, HttpContext http, ICommandHandler<ChooseIepPlacementCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new ChooseIepPlacementCommand(id, b.Kind, b.PeriodsPerWeek, b.SharedActivities, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChooseIepPlacement");

        MapAccommodations(g);
        MapSessionForms(g.MapGroup("/session-forms"));
        MapClassTimetable(g);
    }

    private static void MapAccommodations(RouteGroupBuilder g)
    {
        g.MapGet("/accommodations/offer", async (Guid id, IQueryHandler<GetIepAccommodationOfferQuery, IepAccommodationOffer> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetIepAccommodationOfferQuery(id), ct)))
            .WithName("Iep.GetIepAccommodationOffer");

        g.MapPost("/accommodations", async (Guid id, [FromBody] NewAccommodationRequest b, HttpContext http,
                ICommandHandler<AddIepAccommodationCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddIepAccommodationCommand(
                    id, b.AccommodationId, b.ForAllSubjects, b.SubjectIds, b.Note, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddIepAccommodation");

        g.MapPut("/accommodations/{accommodationId:guid}", async (Guid id, Guid accommodationId, [FromBody] AccommodationRequest b, HttpContext http,
                ICommandHandler<ChangeIepAccommodationCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeIepAccommodationCommand(
                    id, accommodationId, b.ForAllSubjects, b.SubjectIds, b.Note, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeIepAccommodation");

        g.MapDelete("/accommodations/{accommodationId:guid}", async (Guid id, Guid accommodationId, HttpContext http,
                ICommandHandler<RemoveIepAccommodationCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveIepAccommodationCommand(id, accommodationId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveIepAccommodation");

        // It is decided on by the routes for every kind of suggestion.
        g.MapPost("/suggestions/accommodations", async (Guid id, [FromBody] NewAccommodationRequest b, HttpContext http,
                ICommandHandler<SuggestIepAccommodationCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SuggestIepAccommodationCommand(
                    id, b.AccommodationId, b.ForAllSubjects, b.SubjectIds, b.Note, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.SuggestIepAccommodation");
    }

    private static void MapSessionForms(RouteGroupBuilder g)
    {
        g.MapGet("/offer", async (Guid id, IQueryHandler<GetIepSessionFormOfferQuery, IepSessionFormOffer> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetIepSessionFormOfferQuery(id), ct)))
            .WithName("Iep.GetIepSessionFormOffer");

        g.MapPost("/", async (Guid id, [FromBody] SessionFormRequest b, HttpContext http, ICommandHandler<AddIepSessionFormCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddIepSessionFormCommand(id, b.SessionFormId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddIepSessionForm");

        g.MapDelete("/{formId:guid}", async (Guid id, Guid formId, HttpContext http, ICommandHandler<RemoveIepSessionFormCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveIepSessionFormCommand(id, formId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveIepSessionForm");
    }

    private static void MapClassTimetable(RouteGroupBuilder g)
    {
        g.MapPut("/class-timetable", AttachClassTimetableAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(AttachClassTimetableCommand.MaxBytes + 1024 * 1024))
            .WithName("Iep.AttachClassTimetable");

        g.MapGet("/class-timetables/{timetableId:guid}/file", async (Guid id, Guid timetableId, HttpContext http,
                ICommandHandler<OpenClassTimetableCommand, ClassTimetableFile> h, CancellationToken ct) =>
            {
                Result<ClassTimetableFile> result = await h.HandleAsync(new OpenClassTimetableCommand(id, timetableId), ct);
                return result.IsSuccess
                    ? UploadHttp.PrivateFile(http, result.Value!.Content, result.Value.ContentType, result.Value.FileName) : result.ToProblem();
            })
            .WithName("Iep.OpenClassTimetable");

        g.MapGet("/class-timetables/{timetableId:guid}/openings", async (Guid id, Guid timetableId,
                IQueryHandler<ListClassTimetableOpeningsQuery, IReadOnlyList<ClassTimetableOpeningItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListClassTimetableOpeningsQuery(id, timetableId), ct)))
            .WithName("Iep.ListClassTimetableOpenings");
    }

    /// <summary>Multipart form: a file field <c>file</c>.</summary>
    private static async Task<IResult> AttachClassTimetableAsync(
        Guid id, HttpContext http, IFormFile? file, [FromServices] ICommandHandler<AttachClassTimetableCommand, IepItem> handler, CancellationToken ct)
    {
        if (file?.Length > AttachClassTimetableCommand.MaxBytes)
        {
            return Result.Failure(IepErrors.ClassTimetableTooLarge).ToProblem();
        }

        byte[] content = await UploadHttp.ReadAsync(file, ct);
        return R.OkWithETag(
            http, await handler.HandleAsync(new AttachClassTimetableCommand(id, file?.FileName, content, IfMatch.Read(http.Request)), ct), i => i.Version);
    }

    internal sealed record PlacementRequest(string? Kind, int? PeriodsPerWeek, string? SharedActivities);

    internal sealed record AccommodationRequest(bool? ForAllSubjects, IReadOnlyList<Guid>? SubjectIds, string? Note);

    internal sealed record NewAccommodationRequest(Guid? AccommodationId, bool? ForAllSubjects, IReadOnlyList<Guid>? SubjectIds, string? Note);

    internal sealed record SessionFormRequest(Guid? SessionFormId);
}
