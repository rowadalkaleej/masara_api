using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.MedicalLinks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The links on the page of a medical category or diagnosis, by entry kind.</summary>
internal sealed class MedicalLinkEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach (string type in new[] { CatalogDefinitions.MedicalCategory, CatalogDefinitions.MedicalDiagnosis })
        {
            DefinitionTypeSpec spec = CatalogDefinitions.Registry.Get(type);
            RouteGroupBuilder g = app.MapGroup($"/api/v1/catalog/{spec.Segment}/{{id:guid}}/links").WithTags($"Catalog: {spec.Segment}");

            g.MapGet("/", async (Guid id, IQueryHandler<GetMedicalLinksQuery, MedicalLinksPage> h, CancellationToken ct) =>
                    Ok(await h.HandleAsync(new GetMedicalLinksQuery(type, id), ct)))
                .RequirePermission(spec.ViewPermission).WithName($"Catalog.{spec.Segment}.Links");

            g.MapPut("/{entryId:guid}", async (Guid id, Guid entryId, ICommandHandler<SetMedicalLinkCommand, MedicalLinksPage> h, CancellationToken ct) =>
                    Ok(await h.HandleAsync(new SetMedicalLinkCommand(type, id, entryId, true), ct)))
                .RequirePermission(spec.ManagePermission).WithName($"Catalog.{spec.Segment}.AddLink");

            g.MapDelete("/{entryId:guid}", async (Guid id, Guid entryId, ICommandHandler<SetMedicalLinkCommand, MedicalLinksPage> h, CancellationToken ct) =>
                    Ok(await h.HandleAsync(new SetMedicalLinkCommand(type, id, entryId, false), ct)))
                .RequirePermission(spec.ManagePermission).WithName($"Catalog.{spec.Segment}.RemoveLink");
        }
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
}
