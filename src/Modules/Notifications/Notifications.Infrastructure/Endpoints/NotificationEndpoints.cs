using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Notifications.Contracts;
using SharedKernel;

namespace Notifications.Infrastructure.Endpoints;

/// <summary>In-app notifications of the signed-in user, templates and the delivery log (notifications.md).</summary>
internal sealed class NotificationEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder me = app.MapGroup("/api/v1/notifications/me").WithTags("Notifications").RequireAuthorization();

        me.MapGet("/", async ([FromQuery] bool? unread, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListMyNotificationsQuery, MyNotifications> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListMyNotificationsQuery(unread ?? false, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Notifications.Mine");

        me.MapPost("/{id:guid}/read", async (Guid id, ICommandHandler<MarkNotificationReadCommand> h, CancellationToken ct) =>
                NoContent(await h.HandleAsync(new MarkNotificationReadCommand(id), ct)))
            .WithName("Notifications.MarkRead");

        me.MapPost("/read-all", async (ICommandHandler<MarkAllNotificationsReadCommand> h, CancellationToken ct) =>
                NoContent(await h.HandleAsync(new MarkAllNotificationsReadCommand(), ct)))
            .WithName("Notifications.MarkAllRead");

        RouteGroupBuilder g = app.MapGroup("/api/v1/notifications").WithTags("Notifications: administration");

        g.MapGet("/templates", async (IQueryHandler<ListTemplatesQuery, IReadOnlyList<TemplateItem>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListTemplatesQuery(), ct)))
            .RequirePermission(NotificationsPermissions.TemplatesManage).WithName("Notifications.ListTemplates");

        g.MapPut("/templates/{id:guid}", async (Guid id, [FromBody] TemplateInput body, HttpContext http,
                ICommandHandler<UpdateTemplateCommand, TemplateItem> h, CancellationToken ct) =>
            {
                Result<TemplateItem> result = await h.HandleAsync(new UpdateTemplateCommand(id, body, IfMatch.Read(http.Request)), ct);
                if (result.IsSuccess)
                {
                    IfMatch.WriteETag(http.Response, result.Value!.Version);
                }

                return Ok(result);
            })
            .RequirePermission(NotificationsPermissions.TemplatesManage).WithName("Notifications.UpdateTemplate");

        g.MapGet("/deliveries", async ([FromQuery] string? status, [FromQuery] string? channel, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListDeliveriesQuery, PageResponse<DeliveryItem>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListDeliveriesQuery(status, channel, page ?? 1, pageSize ?? 50), ct)))
            .RequirePermission(NotificationsPermissions.DeliveriesView).WithName("Notifications.ListDeliveries");

        g.MapPost("/deliveries/{id:guid}/retry", async (Guid id, ICommandHandler<RetryDeliveryCommand, DeliveryItem> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new RetryDeliveryCommand(id), ct)))
            .RequirePermission(NotificationsPermissions.DeliveriesView).WithName("Notifications.RetryDelivery");
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    private static IResult NoContent(Result result) => result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
}
