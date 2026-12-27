using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The services of an IEP, by the access rules of the other routes of the IEP. A service is deleted from a Draft
/// only: on an Active IEP it gets an end date.</summary>
internal sealed class IepServiceEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/ieps/{id:guid}").WithTags("Iep: Services").RequireAuthorization();

        g.MapGet("/services/offer", async (Guid id, IQueryHandler<GetIepServiceOfferQuery, IepServiceOffer> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetIepServiceOfferQuery(id), ct)))
            .WithName("Iep.GetIepServiceOffer");

        g.MapGet("/services/staff", async (Guid id, [FromQuery] string? search, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListIepBranchStaffQuery, PageResponse<IepPerson>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListIepBranchStaffQuery(id, search, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Iep.ListIepBranchStaff");

        MapSessionServices(g.MapGroup("/session-services"));
        MapSupportServices(g.MapGroup("/support-services"));
        MapSuggestions(g.MapGroup("/suggestions"));
        MapMedicalSupport(g.MapGroup("/medical-support"));
    }

    private static void MapSessionServices(RouteGroupBuilder g)
    {
        g.MapPost("/", async (Guid id, [FromBody] NewSessionServiceRequest b, HttpContext http, ICommandHandler<AddSessionServiceCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddSessionServiceCommand(
                    id, b.ServiceId, b.ProviderId, b.SessionsPerWeek, b.SessionMinutes, b.Mode, b.StartDate, b.EndDate, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddSessionService");

        g.MapPut("/{serviceId:guid}", async (Guid id, Guid serviceId, [FromBody] SessionServiceRequest b, HttpContext http,
                ICommandHandler<ChangeSessionServiceCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeSessionServiceCommand(
                    id, serviceId, b.ServiceId, b.SessionsPerWeek, b.SessionMinutes, b.Mode, b.StartDate, b.EndDate, b.ConfirmedDays, IfMatch.Read(http.Request)), ct),
                    i => i.Version))
            .WithName("Iep.ChangeSessionService");

        g.MapPut("/{serviceId:guid}/total", async (Guid id, Guid serviceId, [FromBody] TotalRequest b, HttpContext http,
                ICommandHandler<SetTotalSessionsCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new SetTotalSessionsCommand(id, serviceId, b.TotalSessions, b.ConfirmedDays, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.SetTotalSessions");

        g.MapPut("/{serviceId:guid}/provider", async (Guid id, Guid serviceId, [FromBody] ProviderRequest b, HttpContext http,
                ICommandHandler<ChangeServiceProviderCommand, ServiceProviderChange> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new ChangeServiceProviderCommand(id, serviceId, b.ProviderId, b.TakenOver, b.ConfirmedDays, IfMatch.Read(http.Request)), ct),
                    c => c.Iep.Version))
            .WithName("Iep.ChangeServiceProvider");

        g.MapPost("/{serviceId:guid}/end", async (Guid id, Guid serviceId, [FromBody] EndSessionServiceRequest b, HttpContext http,
                ICommandHandler<EndSessionServiceCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new EndSessionServiceCommand(id, serviceId, b.EndDate, b.ConfirmedDays, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.EndSessionService");

        g.MapDelete("/{serviceId:guid}", async (Guid id, Guid serviceId, HttpContext http, ICommandHandler<RemoveSessionServiceCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveSessionServiceCommand(id, serviceId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveSessionService");
    }

    private static void MapSupportServices(RouteGroupBuilder g)
    {
        g.MapPost("/", async (Guid id, [FromBody] SupportServiceRequest b, HttpContext http, ICommandHandler<AddSupportServiceCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddSupportServiceCommand(
                    id, b.ServiceId, b.Goal, b.Activities, b.StartDate, b.EndDate, b.ResponsibleId, b.OutsideCentre, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddSupportService");

        g.MapPut("/{serviceId:guid}", async (Guid id, Guid serviceId, [FromBody] SupportServiceRequest b, HttpContext http,
                ICommandHandler<ChangeSupportServiceCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeSupportServiceCommand(
                    id, serviceId, b.ServiceId, b.Goal, b.Activities, b.StartDate, b.EndDate, b.ResponsibleId, b.OutsideCentre, IfMatch.Read(http.Request)), ct),
                    i => i.Version))
            .WithName("Iep.ChangeSupportService");

        g.MapPost("/{serviceId:guid}/end", async (Guid id, Guid serviceId, [FromBody] EndRequest b, HttpContext http,
                ICommandHandler<EndSupportServiceCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new EndSupportServiceCommand(id, serviceId, b.EndDate, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.EndSupportService");

        g.MapDelete("/{serviceId:guid}", async (Guid id, Guid serviceId, HttpContext http, ICommandHandler<RemoveSupportServiceCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveSupportServiceCommand(id, serviceId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveSupportService");
    }

    /// <summary>Each kind has a route to suggest one. Deciding is the same for all of them.</summary>
    private static void MapSuggestions(RouteGroupBuilder g)
    {
        g.MapPost("/support-services", async (Guid id, [FromBody] SupportServiceRequest b, HttpContext http,
                ICommandHandler<SuggestSupportServiceCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SuggestSupportServiceCommand(
                    id, b.ServiceId, b.Goal, b.Activities, b.StartDate, b.EndDate, b.ResponsibleId, b.OutsideCentre, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.SuggestSupportService");

        g.MapPost("/{suggestionId:guid}/approve", async (Guid id, Guid suggestionId, HttpContext http,
                ICommandHandler<ApproveSuggestionCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ApproveSuggestionCommand(id, suggestionId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ApproveSuggestion");

        g.MapPost("/{suggestionId:guid}/reject", async (Guid id, Guid suggestionId, [FromBody] RejectRequest b, HttpContext http,
                ICommandHandler<RejectSuggestionCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RejectSuggestionCommand(id, suggestionId, b.Reason, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RejectSuggestion");
    }

    private static void MapMedicalSupport(RouteGroupBuilder g)
    {
        g.MapPut("/staff-note", async (Guid id, [FromBody] MedicalTextRequest b, HttpContext http, ICommandHandler<ChangeStaffMedicalNoteCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeStaffMedicalNoteCommand(id, b.Text, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeStaffMedicalNote");

        g.MapPut("/medications", async (Guid id, [FromBody] MedicalTextRequest b, HttpContext http, ICommandHandler<ChangeMedicationsCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeMedicationsCommand(id, b.Text, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeMedications");
    }

    internal sealed record NewSessionServiceRequest(
        Guid? ServiceId, Guid? ProviderId, int? SessionsPerWeek, int? SessionMinutes, string? Mode, DateOnly? StartDate, DateOnly? EndDate);

    internal sealed record SessionServiceRequest(
        Guid? ServiceId, int? SessionsPerWeek, int? SessionMinutes, string? Mode, DateOnly? StartDate, DateOnly? EndDate,
        IReadOnlyList<DateOnly>? ConfirmedDays);

    internal sealed record TotalRequest(int? TotalSessions, IReadOnlyList<DateOnly>? ConfirmedDays);

    internal sealed record EndSessionServiceRequest(DateOnly? EndDate, IReadOnlyList<DateOnly>? ConfirmedDays);

    internal sealed record ProviderRequest(Guid? ProviderId, IReadOnlyList<ObjectiveTakenOver>? TakenOver, IReadOnlyList<DateOnly>? ConfirmedDays);

    internal sealed record EndRequest(DateOnly? EndDate);

    internal sealed record SupportServiceRequest(
        Guid? ServiceId, string? Goal, string? Activities, DateOnly? StartDate, DateOnly? EndDate, Guid? ResponsibleId, string? OutsideCentre);

    internal sealed record RejectRequest(string? Reason);

    internal sealed record MedicalTextRequest(string? Text);
}
