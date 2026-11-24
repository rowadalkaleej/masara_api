using BuildingBlocks.Web;
using BuildingBlocks.Web.Definitions;
using Catalog.Contracts;
using Microsoft.AspNetCore.Routing;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The common definition routes of every Catalog definition type, at <c>/api/v1/catalog/{segment}</c>.</summary>
internal sealed class CatalogDefinitionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapDefinitionEndpoints<CatalogDefinitions>(CatalogDefinitions.Registry, "Catalog");
}
