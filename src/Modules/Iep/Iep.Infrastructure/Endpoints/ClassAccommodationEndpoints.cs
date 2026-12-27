using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The accommodations for the teachers of the students' groups, apart from the routes of the IEP, which answer them 404. A sign-in
/// only on the route: the handlers go by who teaches the group now.</summary>
internal sealed class ClassAccommodationEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep").WithTags("Iep: Accommodations in class").RequireAuthorization();

        g.MapGet("/students/{studentId:guid}/accommodations", async (Guid studentId, IQueryHandler<GetClassAccommodationsQuery, ClassAccommodations> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetClassAccommodationsQuery(studentId), ct)))
            .WithName("Iep.GetClassAccommodations");

        g.MapGet("/accommodations/mine", async (IQueryHandler<ListMyClassAccommodationsQuery, IReadOnlyList<ClassAccommodations>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMyClassAccommodationsQuery(), ct)))
            .WithName("Iep.ListMyClassAccommodations");

        g.MapPost("/accommodations/mine/seen", async ([FromBody] SeenRequest b, ICommandHandler<MarkClassAccommodationsSeenCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new MarkClassAccommodationsSeenCommand(b.Seen), ct)))
            .WithName("Iep.MarkClassAccommodationsSeen");
    }

    internal sealed record SeenRequest(IReadOnlyList<SeenAccommodations>? Seen);
}
