using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;
using Students.Contracts;
using Students.Contracts.MyChildren;
using Students.Contracts.Students;

namespace Students.Infrastructure.Endpoints;

/// <summary>The Parent area (students plan ST4): own children only, 404 for any other student.</summary>
internal sealed class MyChildrenEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/students/my-children").WithTags("Students: my children")
            .RequirePermission(StudentsPermissions.MyChildrenView);

        g.MapGet("/", async (IQueryHandler<ListMyChildrenQuery, IReadOnlyList<MyChildItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMyChildrenQuery(), ct)))
            .WithName("Students.MyChildren");

        g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetMyChildQuery, MyChildDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetMyChildQuery(id), ct)))
            .WithName("Students.MyChild");

        g.MapGet("/{id:guid}/results", async (Guid id, [Microsoft.AspNetCore.Mvc.FromQuery] Guid? academicYearId,
                IQueryHandler<GetMyChildResultsQuery, IReadOnlyList<Contracts.Scores.YearResults>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetMyChildResultsQuery(id, academicYearId), ct)))
            .WithName("Students.MyChildResults");

        g.MapGet("/{id:guid}/photo", async (Guid id, HttpContext http, IQueryHandler<GetMyChildPhotoQuery, StudentPhoto> h, CancellationToken ct) =>
            {
                Result<StudentPhoto> result = await h.HandleAsync(new GetMyChildPhotoQuery(id), ct);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                http.Response.Headers.CacheControl = "private, no-cache";
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return TypedResults.Stream(result.Value!.Content, result.Value.ContentType);
            })
            .WithName("Students.MyChildPhoto");
    }
}
