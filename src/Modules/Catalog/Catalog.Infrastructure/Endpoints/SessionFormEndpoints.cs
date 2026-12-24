using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.SessionForms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The session forms that fit a student and their care team.</summary>
internal sealed class SessionFormEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGroup("/api/v1/catalog").WithTags("Catalog: session forms")
            .MapGet("/session-forms/fitting", async ([FromQuery] Guid? category, [FromQuery] Guid[]? diagnoses, [FromQuery] Guid[]? disciplines,
                IQueryHandler<ListFittingSessionFormsQuery, IReadOnlyList<SessionForm>> h, CancellationToken ct) =>
            {
                Result<IReadOnlyList<SessionForm>> result = await h.HandleAsync(new ListFittingSessionFormsQuery(category, diagnoses ?? [], disciplines ?? []), ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
            })
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.ListFittingSessionForms");
}
