using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>What a guardian reads of the IEPs of their child, apart from the routes of the IEP, which answer them 404. A sign-in only on the
/// route: the handler answers 404 to anyone who is not the child's guardian. Nothing here is written.</summary>
internal sealed class GuardianIepEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/iep/my-children/{studentId:guid}/ieps",
                async (Guid studentId, [FromQuery] Guid? termId, IQueryHandler<GetGuardianIepQuery, GuardianIepPage> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new GetGuardianIepQuery(studentId, termId), ct)))
            .WithTags("Iep: guardian's view").RequireAuthorization().WithName("Iep.GetGuardianIep");
}
