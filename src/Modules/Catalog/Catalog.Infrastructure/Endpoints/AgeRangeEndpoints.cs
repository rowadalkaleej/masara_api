using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>What is linked to an Age range, and which of its IEP templates is the default. A link is added and removed on the
/// entry itself, as its <c>ageRanges</c>.</summary>
internal sealed class AgeRangeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/catalog/age-ranges/{id:guid}").WithTags("Catalog: age-ranges");

        g.MapGet("/links", async (Guid id, IQueryHandler<GetAgeRangeLinksQuery, AgeRangeLinksPage> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new GetAgeRangeLinksQuery(id), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.GetAgeRangeLinks");

        g.MapPut("/default-template/{templateId:guid}", async (Guid id, Guid templateId,
                ICommandHandler<SetDefaultTemplateCommand, AgeRangeLinksPage> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new SetDefaultTemplateCommand(id, templateId), ct)))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.SetDefaultTemplate");
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
}
