using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The reviews of an IEP, by the access rules of the other routes of the IEP. No route is for guardians.</summary>
internal sealed class IepReviewEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/ieps/{id:guid}").WithTags("Iep: Reviews").RequireAuthorization();

        g.MapPost("/reviews", async (Guid id, [FromBody] ReviewRequest b, HttpContext http, ICommandHandler<RecordIepReviewCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new RecordIepReviewCommand(id, b.ReviewedOn, b.Decisions, b.Recommendations, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RecordIepReview");

        g.MapPut("/reviews/{reviewId:guid}", async (Guid id, Guid reviewId, [FromBody] ReviewRequest b, HttpContext http,
                ICommandHandler<CorrectIepReviewCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new CorrectIepReviewCommand(id, reviewId, b.ReviewedOn, b.Decisions, b.Recommendations, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.CorrectIepReview");

        g.MapDelete("/reviews/{reviewId:guid}", async (Guid id, Guid reviewId, HttpContext http, ICommandHandler<RemoveIepReviewCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveIepReviewCommand(id, reviewId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveIepReview");

        g.MapPut("/reviews/{reviewId:guid}/my-view", async (Guid id, Guid reviewId, [FromBody] ViewRequest b, HttpContext http,
                ICommandHandler<WriteReviewViewCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new WriteReviewViewCommand(id, reviewId, b.Text, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.WriteReviewView");

        g.MapPut("/reviews/{reviewId:guid}/file", (Guid id, Guid reviewId, HttpContext http, IFormFile? file,
                [FromServices] ICommandHandler<AttachReviewFileCommand, IepItem> h, CancellationToken ct) =>
                IepFileHttp.AttachAsync(http, file, IepErrors.ReviewFileTooLarge, (content, version) =>
                    h.HandleAsync(new AttachReviewFileCommand(id, reviewId, file?.FileName, content, version), ct), ct))
            .TakesIepFile().WithName("Iep.AttachReviewFile");

        g.MapGet("/review-files/{fileId:guid}/file", async (Guid id, Guid fileId, HttpContext http,
                ICommandHandler<OpenReviewFileCommand, IepFileContent> h, CancellationToken ct) =>
                IepFileHttp.Serve(http, await h.HandleAsync(new OpenReviewFileCommand(id, fileId), ct)))
            .WithName("Iep.OpenReviewFile");

        g.MapGet("/review-files/{fileId:guid}/openings", async (Guid id, Guid fileId,
                IQueryHandler<ListReviewFileOpeningsQuery, IReadOnlyList<IepFileOpeningItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListReviewFileOpeningsQuery(id, fileId), ct)))
            .WithName("Iep.ListReviewFileOpenings");
    }

    internal sealed record ReviewRequest(DateOnly? ReviewedOn, IReadOnlyList<ReviewDecisionValues>? Decisions, string? Recommendations);

    internal sealed record ViewRequest(string? Text);
}
