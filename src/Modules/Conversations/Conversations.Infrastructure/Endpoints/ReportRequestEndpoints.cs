using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Conversations.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Students.Contracts;

namespace Conversations.Infrastructure.Endpoints;

/// <summary>What only a report request has. For the rest it is on the routes of <see cref="ConversationEndpoints"/>, like every conversation.</summary>
internal sealed class ReportRequestEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/conversations").WithTags("Conversations").RequireAuthorization();

        g.MapPost("/report-requests", async ([FromBody] OpenRequest body, ICommandHandler<OpenReportRequestCommand, ConversationDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new OpenReportRequestCommand(body.StudentId ?? Guid.Empty, body.Note ?? string.Empty), ct),
                    c => $"/api/v1/conversations/{c.Id}"))
            .RequirePermission(StudentsPermissions.MyChildrenView).WithName("Conversations.OpenReportRequest");

        // No route permission: who answers follows from who takes part.
        g.MapPost("/{id:guid}/reports", async (Guid id, [FromBody] LinkRequest body, ICommandHandler<LinkReportCommand, ConversationLine> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new LinkReportCommand(id, body.ReportId ?? Guid.Empty), ct), _ => $"/api/v1/conversations/{id}"))
            .WithName("Conversations.LinkReport");

        g.MapPost("/{id:guid}/reports/{reportId:guid}/remove", async (Guid id, Guid reportId, ICommandHandler<RemoveReportLinkCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new RemoveReportLinkCommand(id, reportId), ct)))
            .WithName("Conversations.RemoveReportLink");
    }

    internal sealed record OpenRequest(Guid? StudentId, string? Note);

    internal sealed record LinkRequest(Guid? ReportId);
}
