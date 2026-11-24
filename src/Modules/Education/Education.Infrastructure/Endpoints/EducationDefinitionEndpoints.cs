using BuildingBlocks.Web;
using BuildingBlocks.Web.Definitions;
using Education.Contracts;
using Microsoft.AspNetCore.Routing;

namespace Education.Infrastructure.Endpoints;

/// <summary>The common definition routes of every Education definition type, at <c>/api/v1/education/{segment}</c>.</summary>
internal sealed class EducationDefinitionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapDefinitionEndpoints<EducationDefinitions>(EducationDefinitions.Registry, "Education");
}
