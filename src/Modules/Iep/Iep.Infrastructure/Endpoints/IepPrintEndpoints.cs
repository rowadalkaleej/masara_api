using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>Printing an IEP, by the access rules of its changes. The API gives what the page needs, and the page is laid out and printed by the
/// web.</summary>
internal sealed class IepPrintEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/ieps/{id:guid}").WithTags("Iep: Printing").RequireAuthorization();

        g.MapGet("/print", async (Guid id, ICommandHandler<PrintIepCommand, IepPrint> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new PrintIepCommand(id), ct)))
            .WithName("Iep.PrintIep");

        g.MapGet("/printings", async (Guid id, IQueryHandler<ListIepPrintingsQuery, IReadOnlyList<IepPrintingItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListIepPrintingsQuery(id), ct)))
            .WithName("Iep.ListIepPrintings");
    }
}
