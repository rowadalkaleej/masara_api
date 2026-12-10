using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Definitions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;
using P = Diagnosis.Contracts.DiagnosisPermissions;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>Diagnosis categories and diagnoses (plan A2). Reads: any Diagnosis permission or <c>catalog.view</c>;
/// writes: <c>diagnosis.definitions.manage</c>; review: <c>catalog.definitions.review</c>.</summary>
internal sealed class DefinitionEndpoints : IEndpoint
{
    internal const string CatalogView = "catalog.view";
    internal const string DefinitionsReview = "catalog.definitions.review";

    internal static readonly string[] Readers =
    [
        CatalogView, P.DefinitionsManage, P.RecordsView, P.RecordsViewAssigned, P.RecordsManage, P.RecordsSuggest, P.EvaluationsView, P.EvaluationsManage,
        P.EvaluationsFill,
    ];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: definitions");

        g.MapGet("/categories", async ([FromQuery] bool? includeInactive, IQueryHandler<ListCategoriesQuery, IReadOnlyList<CategoryItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListCategoriesQuery(includeInactive ?? true), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.ListCategories");

        g.MapPost("/categories", async ([FromBody] CategoryInput body, ICommandHandler<CreateCategoryCommand, CategoryItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new CreateCategoryCommand(body), ct), x => $"/api/v1/diagnosis/categories/{x.Id}"))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.CreateCategory");

        g.MapPut("/categories/{id:guid}", async (Guid id, [FromBody] CategoryInput body, HttpContext http, ICommandHandler<UpdateCategoryCommand, CategoryItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateCategoryCommand(id, body, IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.UpdateCategory");

        g.MapPost("/categories/{id:guid}/status", async (Guid id, [FromBody] StatusRequest body, ICommandHandler<SetCategoryStatusCommand, CategoryItem> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetCategoryStatusCommand(id, body.Active), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.SetCategoryStatus");

        g.MapPost("/categories/{id:guid}/review", async (Guid id, ICommandHandler<ReviewCategoryCommand, CategoryItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ReviewCategoryCommand(id), ct)))
            .RequirePermission(DefinitionsReview).WithName("Diagnosis.ReviewCategory");

        g.MapDelete("/categories/{id:guid}", async (Guid id, ICommandHandler<DeleteCategoryCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteCategoryCommand(id), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.DeleteCategory");

        g.MapPost("/categories/order", async ([FromBody] OrderRequest body, ICommandHandler<ReorderCategoriesCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new ReorderCategoriesCommand(body.ParentId, body.OrderedIds ?? []), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.ReorderCategories");

        g.MapGet("/diagnoses", async ([FromQuery] string? search, [FromQuery] Guid? categoryId, [FromQuery] string? status, [FromQuery] string? review,
                [FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<ListDiagnosesQuery, PageResponse<DiagnosisListItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListDiagnosesQuery(search, categoryId, status, review, page ?? 1, pageSize ?? 50), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.ListDiagnoses");

        g.MapGet("/diagnoses/lookup", async ([FromQuery] string? search, [FromQuery] bool? includeInactive,
                IQueryHandler<LookupDiagnosesQuery, IReadOnlyList<DiagnosisLookupItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new LookupDiagnosesQuery(search, includeInactive ?? false), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.LookupDiagnoses");

        g.MapGet("/diagnoses/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetDiagnosisQuery, DiagnosisDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetDiagnosisQuery(id), ct), x => x.Version))
            .RequireAnyPermission(Readers).WithName("Diagnosis.GetDiagnosis");

        g.MapPost("/diagnoses", async ([FromBody] DiagnosisInput body, ICommandHandler<CreateDiagnosisCommand, DiagnosisDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new CreateDiagnosisCommand(body), ct), x => $"/api/v1/diagnosis/diagnoses/{x.Id}"))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.CreateDiagnosis");

        g.MapPut("/diagnoses/{id:guid}", async (Guid id, [FromBody] DiagnosisInput body, HttpContext http, ICommandHandler<UpdateDiagnosisCommand, DiagnosisDetails> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateDiagnosisCommand(id, body, IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.UpdateDiagnosis");

        g.MapPost("/diagnoses/{id:guid}/status", async (Guid id, [FromBody] StatusRequest body, ICommandHandler<SetDiagnosisStatusCommand, DiagnosisDetails> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetDiagnosisStatusCommand(id, body.Active), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.SetDiagnosisStatus");

        g.MapPost("/diagnoses/{id:guid}/review", async (Guid id, ICommandHandler<ReviewDiagnosisCommand, DiagnosisDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ReviewDiagnosisCommand(id), ct)))
            .RequirePermission(DefinitionsReview).WithName("Diagnosis.ReviewDiagnosis");

        g.MapDelete("/diagnoses/{id:guid}", async (Guid id, ICommandHandler<DeleteDiagnosisCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteDiagnosisCommand(id), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.DeleteDiagnosis");

        g.MapGet("/noor-categories", async (IQueryHandler<ListNoorCategoriesQuery, IReadOnlyList<NamedItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListNoorCategoriesQuery(), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.ListNoorCategories");

        g.MapGet("/instruments", async (IQueryHandler<ListInstrumentsQuery, IReadOnlyList<NamedItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListInstrumentsQuery(), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.ListInstruments");
    }

    internal sealed record StatusRequest(bool Active);

    internal sealed record OrderRequest(Guid? ParentId, IReadOnlyList<Guid>? OrderedIds);
}

internal static class R
{
    public static IResult Ok<T>(Result<T> r) => r.IsSuccess ? TypedResults.Ok(r.Value) : r.ToProblem();

    public static IResult NoContent(Result r) => r.IsSuccess ? TypedResults.NoContent() : r.ToProblem();

    public static IResult Created<T>(Result<T> r, Func<T, string> loc) => r.IsSuccess ? TypedResults.Created(loc(r.Value!), r.Value) : r.ToProblem();

    public static IResult OkWithETag<T>(HttpContext http, Result<T> r, Func<T, uint> v)
    {
        if (r.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, v(r.Value!));
        }

        return Ok(r);
    }
}
