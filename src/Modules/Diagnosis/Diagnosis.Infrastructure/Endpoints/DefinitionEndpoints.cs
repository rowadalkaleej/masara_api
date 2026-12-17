using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Diagnosis.Contracts.Definitions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;
using P = Diagnosis.Contracts.DiagnosisPermissions;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>Diagnosis categories and diagnoses (Diagnosis v2 step 1, backend.md §4). Reads:
/// <c>diagnosis.definitions.view</c> or <c>manage</c>; writes: <c>diagnosis.definitions.manage</c>.</summary>
internal sealed class DefinitionEndpoints : IEndpoint
{
    private static readonly string[] Readers = [P.DefinitionsView, P.DefinitionsManage];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: definitions");
        MapCategories(g);
        MapDiagnoses(g);
    }

    private static void MapCategories(RouteGroupBuilder g)
    {
        g.MapGet("/categories/tree", async ([FromQuery] bool? includeInactive, [FromQuery] bool? includeDiagnoses,
                IQueryHandler<GetCategoryTreeQuery, IReadOnlyList<CategoryNode>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetCategoryTreeQuery(includeInactive ?? true, includeDiagnoses ?? false), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.CategoryTree");

        g.MapGet("/categories", async ([FromQuery] string? search, [FromQuery] Guid? parentId, [FromQuery] int? level, [FromQuery] bool? active,
                [FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<ListCategoriesQuery, PageResponse<CategoryItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListCategoriesQuery(search, parentId, level, active, page ?? 1, pageSize ?? 50), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.ListCategories");

        g.MapGet("/categories/lookup", async ([FromQuery] string? search, [FromQuery] Guid? parentId, [FromQuery] Guid? ancestorId, [FromQuery] string? ids,
                [FromQuery] int? limit, [FromQuery] bool? includeInactive, IQueryHandler<LookupCategoriesQuery, IReadOnlyList<DefinitionSummary>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new LookupCategoriesQuery(search, parentId, ancestorId, ParseIds(ids), limit ?? 50, includeInactive ?? false), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.LookupCategories");

        g.MapGet("/categories/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetCategoryQuery, CategoryItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetCategoryQuery(id), ct), x => x.Version))
            .RequireAnyPermission(Readers).WithName("Diagnosis.GetCategory");

        g.MapGet("/categories/{id:guid}/usage", async (Guid id, IQueryHandler<GetCategoryUsageQuery, IReadOnlyList<UsageItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetCategoryUsageQuery(id), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.CategoryUsage");

        g.MapPost("/categories", async ([FromBody] CategoryBody body, HttpContext http, ICommandHandler<CreateCategoryCommand, CategoryItem> h,
                CancellationToken ct) =>
                R.Created(http, await h.HandleAsync(
                    new CreateCategoryCommand(body.Code ?? string.Empty, body.NameAr ?? string.Empty, body.NameEn ?? string.Empty, body.DescriptionAr,
                        body.DescriptionEn, body.ParentId), ct),
                    x => $"/api/v1/diagnosis/categories/{x.Id}", x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.CreateCategory");

        g.MapPut("/categories/{id:guid}", async (Guid id, [FromBody] CategoryBody body, HttpContext http,
                ICommandHandler<UpdateCategoryCommand, CategoryItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new UpdateCategoryCommand(id, body.NameAr ?? string.Empty, body.NameEn ?? string.Empty, body.DescriptionAr, body.DescriptionEn,
                        IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.UpdateCategory");

        g.MapPost("/categories/{id:guid}/move", async (Guid id, [FromBody] MoveBody body, HttpContext http,
                ICommandHandler<MoveCategoryCommand, CategoryItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new MoveCategoryCommand(id, body.ParentId, IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.MoveCategory");

        g.MapPost("/categories/{id:guid}/status", async (Guid id, [FromBody] StatusBody body, HttpContext http,
                ICommandHandler<SetCategoryStatusCommand, CategoryItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetCategoryStatusCommand(id, body.Active), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.SetCategoryStatus");

        g.MapPut("/categories/order", async ([FromBody] CategoryOrderBody body, ICommandHandler<ReorderCategoriesCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new ReorderCategoriesCommand(body.ParentId, body.Ids ?? []), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.ReorderCategories");

        g.MapDelete("/categories/{id:guid}", async (Guid id, ICommandHandler<DeleteCategoryCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteCategoryCommand(id), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.DeleteCategory");
    }

    private static void MapDiagnoses(RouteGroupBuilder g)
    {
        g.MapGet("/diagnoses", async ([FromQuery] string? search, [FromQuery] Guid? categoryId, [FromQuery] string? status, [FromQuery] string? nature,
                [FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string? sort, IQueryHandler<ListDiagnosesQuery, PageResponse<DiagnosisListItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListDiagnosesQuery(search, categoryId, status, nature, page ?? 1, pageSize ?? 50, sort), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.ListDiagnoses");

        // `ancestorId` and comma-separated `ids` are what the shared definition picker sends.
        g.MapGet("/diagnoses/lookup", async ([FromQuery] string? search, [FromQuery] Guid? categoryId, [FromQuery] Guid? ancestorId, [FromQuery] string? ids,
                [FromQuery] int? limit, [FromQuery] bool? includeInactive, IQueryHandler<LookupDiagnosesQuery, IReadOnlyList<DiagnosisLookupItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new LookupDiagnosesQuery(search, categoryId ?? ancestorId, ParseIds(ids), limit ?? 50, includeInactive ?? false), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.LookupDiagnoses");

        g.MapGet("/diagnoses/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetDiagnosisQuery, DiagnosisDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetDiagnosisQuery(id), ct), x => x.Version))
            .RequireAnyPermission(Readers).WithName("Diagnosis.GetDiagnosis");

        g.MapGet("/diagnoses/{id:guid}/usage", async (Guid id, IQueryHandler<GetDiagnosisUsageQuery, IReadOnlyList<UsageItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetDiagnosisUsageQuery(id), ct)))
            .RequireAnyPermission(Readers).WithName("Diagnosis.DiagnosisUsage");

        g.MapPost("/diagnoses", async ([FromBody] DiagnosisBody body, HttpContext http, ICommandHandler<CreateDiagnosisCommand, DiagnosisDetails> h,
                CancellationToken ct) =>
                R.Created(http, await h.HandleAsync(
                    new CreateDiagnosisCommand(body.Code ?? string.Empty, body.CategoryId ?? Guid.Empty, body.NameAr ?? string.Empty, body.NameEn ?? string.Empty,
                        body.ShortNameAr, body.ShortNameEn, body.Abbreviation, body.Nature ?? string.Empty, body.DescriptionAr, body.DescriptionEn,
                        body.Classifications), ct),
                    x => $"/api/v1/diagnosis/diagnoses/{x.Id}", x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.CreateDiagnosis");

        g.MapPut("/diagnoses/{id:guid}", async (Guid id, [FromBody] DiagnosisBody body, HttpContext http,
                ICommandHandler<UpdateDiagnosisCommand, DiagnosisDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new UpdateDiagnosisCommand(id, body.CategoryId ?? Guid.Empty, body.NameAr ?? string.Empty, body.NameEn ?? string.Empty, body.ShortNameAr,
                        body.ShortNameEn, body.Abbreviation, body.Nature ?? string.Empty, body.DescriptionAr, body.DescriptionEn, body.Classifications,
                        IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.UpdateDiagnosis");

        g.MapPost("/diagnoses/{id:guid}/activate", async (Guid id, HttpContext http, ICommandHandler<ActivateDiagnosisCommand, DiagnosisDetails> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ActivateDiagnosisCommand(id, IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.ActivateDiagnosis");

        g.MapPost("/diagnoses/{id:guid}/deactivate", async (Guid id, HttpContext http, ICommandHandler<DeactivateDiagnosisCommand, DiagnosisDetails> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new DeactivateDiagnosisCommand(id, IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.DeactivateDiagnosis");

        g.MapPut("/diagnoses/order", async ([FromBody] DiagnosisOrderBody body, ICommandHandler<ReorderDiagnosesCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new ReorderDiagnosesCommand(body.CategoryId ?? Guid.Empty, body.Ids ?? []), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.ReorderDiagnoses");

        g.MapDelete("/diagnoses/{id:guid}", async (Guid id, ICommandHandler<DeleteDiagnosisCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteDiagnosisCommand(id), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.DeleteDiagnosis");
    }

    private static Guid[]? ParseIds(string? ids) =>
        string.IsNullOrWhiteSpace(ids)
            ? null
            : [.. ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => Guid.TryParse(s.Trim(), out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty)];

    internal sealed record CategoryBody(string? Code, string? NameAr, string? NameEn, string? DescriptionAr, string? DescriptionEn, Guid? ParentId);

    internal sealed record MoveBody(Guid? ParentId);

    internal sealed record StatusBody(bool Active);

    internal sealed record CategoryOrderBody(Guid? ParentId, IReadOnlyList<Guid>? Ids);

    internal sealed record DiagnosisOrderBody(Guid? CategoryId, IReadOnlyList<Guid>? Ids);

    internal sealed record DiagnosisBody(
        string? Code, Guid? CategoryId, string? NameAr, string? NameEn, string? ShortNameAr, string? ShortNameEn, string? Abbreviation, string? Nature,
        string? DescriptionAr, string? DescriptionEn, IReadOnlyList<ClassificationDto>? Classifications);
}

internal static class R
{
    public static IResult Ok<T>(Result<T> r) => r.IsSuccess ? TypedResults.Ok(r.Value) : r.ToProblem();

    public static IResult NoContent(Result r) => r.IsSuccess ? TypedResults.NoContent() : r.ToProblem();

    public static IResult Created<T>(HttpContext http, Result<T> r, Func<T, string> location, Func<T, uint> version)
    {
        if (!r.IsSuccess)
        {
            return r.ToProblem();
        }

        IfMatch.WriteETag(http.Response, version(r.Value!));
        return TypedResults.Created(location(r.Value!), r.Value);
    }

    public static IResult OkWithETag<T>(HttpContext http, Result<T> r, Func<T, uint> v)
    {
        if (r.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, v(r.Value!));
        }

        return Ok(r);
    }
}
