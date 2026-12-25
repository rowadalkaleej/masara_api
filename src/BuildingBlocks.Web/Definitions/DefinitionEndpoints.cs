using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace BuildingBlocks.Web.Definitions;

/// <summary>
/// Maps the common definition routes for every type of a module, at <c>/api/v1/{module}/{segment}</c>
/// (requirements §1, api/modules/catalog.md "Endpoints"). Reads need the type's view permission, writes its manage
/// permission, the review stamp its review permission. History is the shared audit endpoint
/// (<c>GET /api/v1/audit?entity=ReferenceDefinition&amp;entityId=…</c>). One more route names definitions of any type of the
/// module by their ids, at <c>/api/v1/{module}/definitions/lookup</c>.
/// </summary>
public static class DefinitionEndpoints
{
    public static IEndpointRouteBuilder MapDefinitionEndpoints<TModule>(this IEndpointRouteBuilder app, DefinitionTypeRegistry registry, string tag)
    {
        foreach (DefinitionTypeSpec spec in registry.All)
        {
            MapType<TModule>(app, spec, tag);
        }

        // Every type of a module is read with the same permission, or this would not start.
        string view = registry.All.Select(s => s.ViewPermission).Distinct(StringComparer.Ordinal).Single();
        app.MapGet($"/api/v1/{registry.Module}/definitions/lookup", async ([FromQuery] string? ids,
                IQueryHandler<NameDefinitionsQuery<TModule>, IReadOnlyList<DefinitionSummary>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new NameDefinitionsQuery<TModule>(ParseIds(ids) ?? []), ct)))
            .WithTags($"{tag}: definitions")
            .RequirePermission(view)
            .WithName($"{Capitalized(registry.Module)}.definitions.Lookup");

        return app;
    }

    private static void MapType<TModule>(IEndpointRouteBuilder app, DefinitionTypeSpec spec, string tag)
    {
        string type = spec.Key;
        string name = $"{Capitalized(spec.Module)}.{spec.Segment}";
        RouteGroupBuilder group = app.MapGroup($"/api/v1/{spec.Module}/{spec.Segment}").WithTags($"{tag}: {spec.Segment}");

        group.MapGet("/", async (HttpContext http, IQueryHandler<ListDefinitionsQuery<TModule>, PageResponse<DefinitionListItem>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListDefinitionsQuery<TModule>(type, ReadFilter(http.Request, spec)), ct)))
            .RequirePermission(spec.ViewPermission)
            .WithName($"{name}.List");

        group.MapGet("/lookup", async ([FromQuery] string? search, [FromQuery] Guid? parentId, [FromQuery] Guid? ancestorId,
                [FromQuery] bool? includeInactive, [FromQuery] string? ids, [FromQuery] int? limit,
                IQueryHandler<LookupDefinitionsQuery<TModule>, IReadOnlyList<DefinitionSummary>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new LookupDefinitionsQuery<TModule>(
                    type, search, parentId, ancestorId, includeInactive ?? false, ParseIds(ids), limit ?? 50), ct)))
            .RequirePermission(spec.ViewPermission)
            .WithName($"{name}.Lookup");

        if (spec.HasEntryRoutes)
        {
            MapEntry<TModule>(group, spec, name);
        }

        if (spec.HasStatusRoutes)
        {
            MapStatus<TModule>(group, spec, name);
        }

        if (spec.HasDeleteRoute)
        {
            group.MapDelete("/{id:guid}", async (Guid id, ICommandHandler<DeleteDefinitionCommand<TModule>> h, CancellationToken ct) =>
                    NoContent(await h.HandleAsync(new DeleteDefinitionCommand<TModule>(type, id), ct)))
                .RequirePermission(spec.ManagePermission)
                .WithName($"{name}.Delete");
        }

        group.MapGet("/{id:guid}/usage", async (Guid id, IQueryHandler<DefinitionUsageQuery<TModule>, IReadOnlyList<UsageCount>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new DefinitionUsageQuery<TModule>(type, id), ct)))
            .RequirePermission(spec.ViewPermission)
            .WithName($"{name}.Usage");

        if (spec.ReviewPermission is { } review)
        {
            group.MapPost("/{id:guid}/review", async (Guid id, HttpContext http, ICommandHandler<ReviewDefinitionCommand<TModule>, DefinitionDetails> h, CancellationToken ct) =>
                    WithETag(http, await h.HandleAsync(new ReviewDefinitionCommand<TModule>(type, id), ct)))
                .RequirePermission(review)
                .WithName($"{name}.Review");
        }

        if (spec.Ordered)
        {
            group.MapPut("/order", async ([FromBody] OrderRequest body, ICommandHandler<ReorderDefinitionsCommand<TModule>> h, CancellationToken ct) =>
                    NoContent(await h.HandleAsync(new ReorderDefinitionsCommand<TModule>(type, body.ParentId, body.Ids ?? []), ct)))
                .RequirePermission(spec.ManagePermission)
                .WithName($"{name}.Reorder");
        }

        if (spec.Revisioned)
        {
            group.MapGet("/{id:guid}/revisions", async (Guid id, IQueryHandler<ListDefinitionRevisionsQuery<TModule>, IReadOnlyList<DefinitionRevisionItem>> h, CancellationToken ct) =>
                    Ok(await h.HandleAsync(new ListDefinitionRevisionsQuery<TModule>(type, id), ct)))
                .RequirePermission(spec.ViewPermission)
                .WithName($"{name}.Revisions");

            group.MapGet("/{id:guid}/revisions/{revision:int}", async (Guid id, int revision,
                    IQueryHandler<GetDefinitionRevisionQuery<TModule>, DefinitionRevisionItem> h, CancellationToken ct) =>
                    Ok(await h.HandleAsync(new GetDefinitionRevisionQuery<TModule>(type, id, revision), ct)))
                .RequirePermission(spec.ViewPermission)
                .WithName($"{name}.Revision");
        }
    }

    private static void MapEntry<TModule>(RouteGroupBuilder group, DefinitionTypeSpec spec, string name)
    {
        string type = spec.Key;

        group.MapPost("/", async ([FromBody] DefinitionInput body, ICommandHandler<CreateDefinitionCommand<TModule>, DefinitionDetails> h, CancellationToken ct) =>
            {
                Result<DefinitionDetails> result = await h.HandleAsync(new CreateDefinitionCommand<TModule>(type, body), ct);
                return result.IsSuccess
                    ? TypedResults.Created($"/api/v1/{spec.Module}/{spec.Segment}/{result.Value!.Id}", result.Value)
                    : result.ToProblem();
            })
            .RequirePermission(spec.ManagePermission)
            .WithName($"{name}.Create");

        group.MapGet("/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetDefinitionQuery<TModule>, DefinitionDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new GetDefinitionQuery<TModule>(type, id), ct)))
            .RequirePermission(spec.ViewPermission)
            .WithName($"{name}.Get");

        group.MapPut("/{id:guid}", async (Guid id, HttpContext http, [FromBody] DefinitionInput body,
                ICommandHandler<UpdateDefinitionCommand<TModule>, DefinitionDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new UpdateDefinitionCommand<TModule>(type, id, body, IfMatch.Read(http.Request)), ct)))
            .RequirePermission(spec.ManagePermission)
            .WithName($"{name}.Update");
    }

    private static void MapStatus<TModule>(RouteGroupBuilder group, DefinitionTypeSpec spec, string name)
    {
        string type = spec.Key;

        group.MapPost("/{id:guid}/activate", async (Guid id, HttpContext http, ICommandHandler<SetDefinitionStatusCommand<TModule>, DefinitionDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new SetDefinitionStatusCommand<TModule>(type, id, true), ct)))
            .RequirePermission(spec.ManagePermission)
            .WithName($"{name}.Activate");

        group.MapPost("/{id:guid}/deactivate", async (Guid id, HttpContext http, ICommandHandler<SetDefinitionStatusCommand<TModule>, DefinitionDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new SetDefinitionStatusCommand<TModule>(type, id, false), ct)))
            .RequirePermission(spec.ManagePermission)
            .WithName($"{name}.Deactivate");
    }

    /// <summary><c>PUT …/order</c>: the siblings under <see cref="ParentId"/> in their new order.</summary>
    public sealed record OrderRequest(Guid? ParentId, IReadOnlyList<Guid>? Ids);

    private static DefinitionListFilter ReadFilter(HttpRequest request, DefinitionTypeSpec spec)
    {
        IQueryCollection q = request.Query;
        Dictionary<string, string> attributes = new(StringComparer.Ordinal);
        foreach (string attribute in spec.FilterAttributes)
        {
            if (q.TryGetValue(attribute, out Microsoft.Extensions.Primitives.StringValues value) && !string.IsNullOrWhiteSpace(value))
            {
                attributes[attribute] = value.ToString();
            }
        }

        return new DefinitionListFilter
        {
            Search = q["search"],
            Active = q["status"].ToString().ToUpperInvariant() switch { "ACTIVE" => true, "INACTIVE" => false, _ => null },
            Review = string.IsNullOrWhiteSpace(q["review"]) ? null : q["review"].ToString(),
            ParentId = Guid.TryParse(q["parentId"], out Guid parent) ? parent : null,
            RootsOnly = q["roots"] == "true",
            AncestorId = Guid.TryParse(q["ancestorId"], out Guid ancestor) ? ancestor : null,
            Attributes = attributes,
            Sort = string.IsNullOrWhiteSpace(q["sort"]) ? null : q["sort"].ToString(),
            Page = int.TryParse(q["page"], out int page) ? page : 1,
            PageSize = int.TryParse(q["pageSize"], out int size) ? size : 50,
        };
    }

    private static string Capitalized(string module) => $"{char.ToUpperInvariant(module[0])}{module[1..]}";

    private static Guid[]? ParseIds(string? ids) =>
        string.IsNullOrWhiteSpace(ids) ? null : [.. ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => Guid.TryParse(s.Trim(), out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty)];

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    private static IResult NoContent(Result result) => result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();

    private static IResult WithETag(HttpContext http, Result<DefinitionDetails> result)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, result.Value!.Version);
        }

        return Ok(result);
    }
}
