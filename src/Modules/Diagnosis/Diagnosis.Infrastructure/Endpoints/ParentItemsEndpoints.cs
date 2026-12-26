using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Diagnosis.Contracts.GuardianView;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>The skill items the Supervisor asks the guardians about, and their answers. A sign-in only on the route; the
/// handlers answer 404 to staff who do not read the student's diagnosis, and under <c>my-children</c> to anyone who is not the
/// child's guardian.</summary>
internal sealed class ParentItemsEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: parent items").RequireAuthorization();

        g.MapGet("/educational-diagnoses/{id:guid}/parent-items",
                async (Guid id, HttpContext http, IQueryHandler<GetParentItemsQuery, ParentItems> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new GetParentItemsQuery(id), ct), p => p.Version))
            .WithName("Diagnosis.GetParentItems");

        g.MapPut("/educational-diagnoses/{id:guid}/parent-items", async (Guid id, [FromBody] ChooseRequest body, HttpContext http,
                ICommandHandler<ChooseParentItemsCommand, ParentItems> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChooseParentItemsCommand(id, body.ItemIds, IfMatch.Read(http.Request)), ct), p => p.Version))
            .WithName("Diagnosis.ChooseParentItems");

        g.MapGet("/my-children/{studentId:guid}/parent-items",
                async (Guid studentId, IQueryHandler<ListAskedParentItemsQuery, IReadOnlyList<AskedParentItems>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListAskedParentItemsQuery(studentId), ct)))
            .WithName("Diagnosis.ListAskedParentItems");

        g.MapPut("/my-children/{studentId:guid}/parent-items/{educationalDiagnosisId:guid}",
                async (Guid studentId, Guid educationalDiagnosisId, [FromBody] AnswerRequest body, HttpContext http,
                    ICommandHandler<AnswerParentItemsCommand, AskedParentItems> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new AnswerParentItemsCommand(
                        studentId, educationalDiagnosisId, body.Answers, IfMatch.Read(http.Request)), ct), p => p.Version))
            .WithName("Diagnosis.AnswerParentItems");

        g.MapGet("/my-children/parent-items-to-answer",
                async (IQueryHandler<ListChildrenToAnswerForQuery, IReadOnlyList<ChildToAnswerFor>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListChildrenToAnswerForQuery(), ct)))
            .WithName("Diagnosis.ListChildrenToAnswerFor");
    }

    internal sealed record ChooseRequest(IReadOnlyList<Guid>? ItemIds);

    internal sealed record AnswerRequest(IReadOnlyList<ParentAnswerInput>? Answers);
}
