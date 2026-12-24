using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>What the catalog offers for a set of medical diagnoses and a category. <c>kind</c> is the kind's route under
/// <c>/catalog</c>.</summary>
internal sealed class OfferEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/catalog/offer").WithTags("Catalog: offer");

        g.MapGet("/{kind}", async (string kind, [FromQuery] Guid[]? diagnoses, [FromQuery] Guid? category,
                IQueryHandler<GetOfferQuery, IReadOnlyList<OfferedEntry>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new GetOfferQuery(CatalogDefinitions.Registry.BySegment(kind)?.Key ?? kind, diagnoses ?? [], category), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.GetOffer");

        g.MapGet("/required-specializations", async ([FromQuery] Guid[]? diagnoses, [FromQuery] Guid? category,
                IQueryHandler<ListRequiredSpecializationsQuery, IReadOnlyList<EntryName>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListRequiredSpecializationsQuery(diagnoses ?? [], category), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.ListRequiredSpecializations");
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
}
