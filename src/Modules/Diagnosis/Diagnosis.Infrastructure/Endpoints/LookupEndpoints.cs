using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Diagnosis.Contracts.Lookups;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using P = Diagnosis.Contracts.DiagnosisPermissions;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>Disciplines, evaluation types, the 0–10 rating and the domain defaults (revision 2). Reads: the definition
/// readers and the evaluation approvers; writes: <c>diagnosis.definitions.manage</c>; the default weak-point line:
/// <c>diagnosis.evaluations.approve</c> (the supervisor, Q2).</summary>
internal sealed class LookupEndpoints : IEndpoint
{
    private static readonly string[] Readers = [.. DefinitionEndpoints.Readers, P.EvaluationsApprove];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: lookups");

        g.MapGet("/disciplines", async ([FromQuery] bool? includeInactive, IQueryHandler<ListDisciplinesQuery, IReadOnlyList<DisciplineItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListDisciplinesQuery(includeInactive ?? true), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.ListDisciplines");

        g.MapPost("/disciplines", async ([FromBody] DisciplineInput body, ICommandHandler<CreateDisciplineCommand, DisciplineItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new CreateDisciplineCommand(body), ct), x => $"/api/v1/diagnosis/disciplines/{x.Id}"))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.CreateDiscipline");

        g.MapPut("/disciplines/{id:guid}", async (Guid id, [FromBody] DisciplineInput body, HttpContext http,
                ICommandHandler<UpdateDisciplineCommand, DisciplineItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateDisciplineCommand(id, body, IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.UpdateDiscipline");

        g.MapPost("/disciplines/{id:guid}/status", async (Guid id, [FromBody] DefinitionEndpoints.StatusRequest body,
                ICommandHandler<SetDisciplineStatusCommand, DisciplineItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetDisciplineStatusCommand(id, body.Active), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.SetDisciplineStatus");

        g.MapDelete("/disciplines/{id:guid}", async (Guid id, ICommandHandler<DeleteDisciplineCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteDisciplineCommand(id), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.DeleteDiscipline");

        g.MapPost("/disciplines/order", async ([FromBody] OrderRequest body, ICommandHandler<ReorderDisciplinesCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new ReorderDisciplinesCommand(body.OrderedIds ?? []), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.ReorderDisciplines");

        g.MapGet("/evaluation-types", async ([FromQuery] bool? includeInactive, IQueryHandler<ListEvaluationTypesQuery, IReadOnlyList<EvaluationTypeItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListEvaluationTypesQuery(includeInactive ?? true), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.ListEvaluationTypes");

        g.MapPost("/evaluation-types", async ([FromBody] EvaluationTypeInput body, ICommandHandler<CreateEvaluationTypeCommand, EvaluationTypeItem> h,
                CancellationToken ct) =>
                R.Created(await h.HandleAsync(new CreateEvaluationTypeCommand(body), ct), x => $"/api/v1/diagnosis/evaluation-types/{x.Id}"))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.CreateEvaluationType");

        g.MapPut("/evaluation-types/{id:guid}", async (Guid id, [FromBody] EvaluationTypeInput body, HttpContext http,
                ICommandHandler<UpdateEvaluationTypeCommand, EvaluationTypeItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateEvaluationTypeCommand(id, body, IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.UpdateEvaluationType");

        g.MapPost("/evaluation-types/{id:guid}/status", async (Guid id, [FromBody] DefinitionEndpoints.StatusRequest body,
                ICommandHandler<SetEvaluationTypeStatusCommand, EvaluationTypeItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetEvaluationTypeStatusCommand(id, body.Active), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.SetEvaluationTypeStatus");

        g.MapDelete("/evaluation-types/{id:guid}", async (Guid id, ICommandHandler<DeleteEvaluationTypeCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteEvaluationTypeCommand(id), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.DeleteEvaluationType");

        g.MapPost("/evaluation-types/order", async ([FromBody] OrderRequest body, ICommandHandler<ReorderEvaluationTypesCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new ReorderEvaluationTypesCommand(body.OrderedIds ?? []), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.ReorderEvaluationTypes");

        g.MapGet("/rating", async (IQueryHandler<GetRatingQuery, Rating> h, CancellationToken ct) => R.Ok(await h.HandleAsync(new GetRatingQuery(), ct)))
            .RequireAnyPermission([.. Readers, P.EvaluationsFill]).WithName("Diagnosis.GetRating");

        g.MapPut("/rating/levels", async ([FromBody] LevelsRequest body, ICommandHandler<SetRatingLevelsCommand, Rating> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetRatingLevelsCommand(body.Levels ?? []), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.SetRatingLevels");

        g.MapPut("/rating/weak-below", async ([FromBody] WeakBelowRequest body, ICommandHandler<SetWeakBelowCommand, Rating> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetWeakBelowCommand(body.WeakBelow), ct)))
            .RequirePermission(P.EvaluationsApprove).WithName("Diagnosis.SetWeakBelow");

        g.MapGet("/domain-disciplines", async (IQueryHandler<ListDomainDisciplinesQuery, IReadOnlyList<DomainDisciplineItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListDomainDisciplinesQuery(), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.ListDomainDisciplines");

        g.MapPut("/domain-disciplines", async ([FromBody] DomainsRequest body, ICommandHandler<SetDomainDisciplinesCommand, IReadOnlyList<DomainDisciplineItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetDomainDisciplinesCommand(body.Items ?? []), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.SetDomainDisciplines");
    }

    internal sealed record OrderRequest(IReadOnlyList<Guid>? OrderedIds);

    internal sealed record LevelsRequest(IReadOnlyList<RatingLevelItem>? Levels);

    internal sealed record WeakBelowRequest(int WeakBelow);

    internal sealed record DomainsRequest(IReadOnlyList<DomainDisciplineInput>? Items);
}
