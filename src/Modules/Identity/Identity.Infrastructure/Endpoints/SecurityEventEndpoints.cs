using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Identity.Contracts;
using Identity.Contracts.Audit;
using Identity.Contracts.SecurityEvents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Identity.Infrastructure.Endpoints;

/// <summary>Security activity (BR-IAM-006) and the cross-module entity audit (BR-012).</summary>
internal sealed class SecurityEventEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder identity = app.MapGroup("/api/v1/identity").WithTags("Identity: security activity");

        identity.MapGet("/security-events", ListAsync)
            .RequirePermission(IdentityPermissions.SecurityEventsView).WithName("Identity.ListSecurityEvents");

        identity.MapGet("/security-events/types", async (IQueryHandler<GetSecurityEventTypesQuery, IReadOnlyList<string>> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new GetSecurityEventTypesQuery(), ct)))
            .RequirePermission(IdentityPermissions.SecurityEventsView).WithName("Identity.ListSecurityEventTypes");

        app.MapGet("/api/v1/audit", ListAuditAsync)
            .WithTags("Audit")
            .RequirePermission(AuditPermissions.View).WithName("Audit.List");
    }

    private static async Task<IResult> ListAsync(
        [FromQuery] string? type,
        [FromQuery] Guid? userId,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] Guid? branchId,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromServices] IQueryHandler<ListSecurityEventsQuery, PageResponse<SecurityEventItem>> handler,
        CancellationToken ct) =>
        EndpointResults.Ok(await handler.HandleAsync(
            new ListSecurityEventsQuery(type, userId, from, to, branchId, page ?? 1, pageSize ?? 20), ct));

    private static async Task<IResult> ListAuditAsync(
        [FromQuery] string? module,
        [FromQuery] string? entity,
        [FromQuery] string? entityId,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromServices] IQueryHandler<ListAuditQuery, PageResponse<AuditEntry>> handler,
        CancellationToken ct) =>
        EndpointResults.Ok(await handler.HandleAsync(
            new ListAuditQuery(module, entity, entityId, from, to, page ?? 1, pageSize ?? 20), ct));
}
