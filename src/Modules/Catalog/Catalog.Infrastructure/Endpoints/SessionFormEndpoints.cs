using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Catalog.Contracts;
using Catalog.Contracts.SessionForms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;
using static Catalog.Infrastructure.Endpoints.EndpointResults;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The session forms that fit a student and their care team, and the publishing of a form. The form itself, which is its Draft,
/// has the common definition routes.</summary>
internal sealed class SessionFormEndpoints : IEndpoint
{
    /// <param name="ReachesRunningIeps">Has to be chosen: true for the running IEPs too, false for new IEPs only.</param>
    internal sealed record PublishRequest(bool? ReachesRunningIeps);

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/catalog/session-forms").WithTags("Catalog: session forms");

        g.MapGet("/fitting", async ([FromQuery] Guid? category, [FromQuery] Guid[]? diagnoses, [FromQuery] Guid[]? disciplines,
                IQueryHandler<ListFittingSessionFormsQuery, IReadOnlyList<SessionForm>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListFittingSessionFormsQuery(category, diagnoses ?? [], disciplines ?? []), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.ListFittingSessionForms");

        g.MapGet("/drafts", async (IQueryHandler<ListSessionFormDraftsQuery, IReadOnlyList<SessionFormDraft>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListSessionFormDraftsQuery(), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.ListSessionFormDrafts");

        g.MapGet("/{id:guid}/versions", async (Guid id, IQueryHandler<GetSessionFormVersionsQuery, SessionFormVersionsPage> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new GetSessionFormVersionsQuery(id), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.GetSessionFormVersions");

        g.MapPost("/{id:guid}/publish", async (Guid id, HttpContext http, [FromBody] PublishRequest body,
                ICommandHandler<PublishSessionFormCommand, DefinitionDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new PublishSessionFormCommand(id, body.ReachesRunningIeps, IfMatch.Read(http.Request)), ct)))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.PublishSessionForm");

        g.MapPost("/{id:guid}/discard-draft", async (Guid id, HttpContext http,
                ICommandHandler<DiscardSessionFormDraftCommand, DefinitionDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new DiscardSessionFormDraftCommand(id, IfMatch.Read(http.Request)), ct)))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.DiscardSessionFormDraft");

        g.MapPost("/{id:guid}/versions/{number:int}/apply-to-running", async (Guid id, int number, HttpContext http,
                ICommandHandler<ApplySessionFormToRunningCommand, DefinitionDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new ApplySessionFormToRunningCommand(id, number, IfMatch.Read(http.Request)), ct)))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.ApplySessionFormToRunning");
    }

    private static IResult WithETag(HttpContext http, Result<DefinitionDetails> result)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, result.Value!.Version);
        }

        return Ok(result);
    }
}
