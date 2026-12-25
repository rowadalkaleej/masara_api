using System.Text.Json;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SharedKernel;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The checklist with its items. The list, the picker, the usage, the state and the review mark are the common
/// definition routes.</summary>
internal sealed class ChecklistEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/catalog/checklists").WithTags("Catalog: checklists");

        g.MapPost("/", async (HttpContext http, [FromBody] ChecklistInput body, ICommandHandler<CreateChecklistCommand, ChecklistDetails> h, CancellationToken ct) =>
            {
                Result<ChecklistDetails> result = await h.HandleAsync(new CreateChecklistCommand(body), ct);
                return WithETag(http, result, c => TypedResults.Created($"/api/v1/catalog/checklists/{c.Id}", c));
            })
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.checklists.Create");

        g.MapGet("/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetChecklistQuery, ChecklistDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new GetChecklistQuery(id), ct), TypedResults.Ok))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.checklists.Get");

        g.MapPut("/{id:guid}", async (Guid id, HttpContext http, [FromBody] ChecklistInput body,
                ICommandHandler<UpdateChecklistCommand, ChecklistDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new UpdateChecklistCommand(id, body, IfMatch.Read(http.Request)), ct), TypedResults.Ok))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.checklists.Update");

        g.MapGet("/{id:guid}/versions", async (Guid id, IQueryHandler<ListChecklistVersionsQuery, IReadOnlyList<ChecklistVersionSummary>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListChecklistVersionsQuery(id), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.checklists.Versions");

        g.MapGet("/{id:guid}/versions/{number:int}", async (Guid id, int number, IQueryHandler<GetChecklistVersionQuery, ChecklistVersionDetails> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new GetChecklistVersionQuery(id, number), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.checklists.Version");

        g.MapGet("/template", async (IQueryHandler<GetChecklistTemplateQuery, byte[]> h, CancellationToken ct) =>
            {
                Result<byte[]> result = await h.HandleAsync(new GetChecklistTemplateQuery(), ct);
                return result.IsSuccess
                    ? TypedResults.File(result.Value!, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "checklist-template.xlsx")
                    : result.ToProblem();
            })
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.checklists.Template");

        AcceptsFile(g.MapPost("/load/preview", async ([AsParameters] Upload upload, IQueryHandler<PreviewChecklistLoadQuery, ChecklistLoadPreview> h, CancellationToken ct) =>
                await PreviewAsync(null, upload, h, ct)))
            .WithName("Catalog.checklists.PreviewLoad");

        AcceptsFile(g.MapPost("/{id:guid}/load/preview", async (Guid id, [AsParameters] Upload upload, IQueryHandler<PreviewChecklistLoadQuery, ChecklistLoadPreview> h, CancellationToken ct) =>
                await PreviewAsync(id, upload, h, ct)))
            .WithName("Catalog.checklists.PreviewLoadVersion");

        AcceptsFile(g.MapPost("/load", async (HttpContext http, [AsParameters] Upload upload, ICommandHandler<LoadChecklistCommand, ChecklistDetails> h, CancellationToken ct) =>
                WithETag(http, await LoadAsync(null, null, upload, h, ct), c => TypedResults.Created($"/api/v1/catalog/checklists/{c.Id}", c))))
            .WithName("Catalog.checklists.Load");

        AcceptsFile(g.MapPost("/{id:guid}/load", async (Guid id, HttpContext http, [AsParameters] Upload upload, ICommandHandler<LoadChecklistCommand, ChecklistDetails> h, CancellationToken ct) =>
                WithETag(http, await LoadAsync(id, IfMatch.Read(http.Request), upload, h, ct), TypedResults.Ok)))
            .WithName("Catalog.checklists.LoadVersion");
    }

    /// <summary>A file a little over the limit still reaches the preview, which says so.</summary>
    private static RouteHandlerBuilder AcceptsFile(RouteHandlerBuilder route) => route
        .RequirePermission(CatalogPermissions.SpecialEducationManage)
        .DisableAntiforgery()
        .WithMetadata(new RequestSizeLimitAttribute(LoadChecklistCommand.MaxBytes + 1024 * 1024));

    private static async Task<IResult> PreviewAsync(
        Guid? id, Upload upload, IQueryHandler<PreviewChecklistLoadQuery, ChecklistLoadPreview> handler, CancellationToken ct)
    {
        Result<(DefinitionInput Input, byte[] File)> read = await upload.ReadAsync(ct);
        return read.IsSuccess ? Ok(await handler.HandleAsync(new PreviewChecklistLoadQuery(id, read.Value.Input, read.Value.File), ct)) : read.ToProblem();
    }

    private static async Task<Result<ChecklistDetails>> LoadAsync(
        Guid? id, uint? expectedVersion, Upload upload, ICommandHandler<LoadChecklistCommand, ChecklistDetails> handler, CancellationToken ct)
    {
        Result<(DefinitionInput Input, byte[] File)> read = await upload.ReadAsync(ct);
        return read.IsSuccess ? await handler.HandleAsync(new LoadChecklistCommand(id, read.Value.Input, read.Value.File, expectedVersion), ct) : read.Error;
    }

    /// <summary>Multipart form: a file field <c>file</c>, and a field <c>checklist</c> with the JSON body of the hand form.
    /// Its items come from the file.</summary>
    internal sealed record Upload(IFormFile? File, [FromForm] string? Checklist, IOptions<JsonOptions> Json)
    {
        public async Task<Result<(DefinitionInput Input, byte[] File)>> ReadAsync(CancellationToken ct)
        {
            List<FieldError> errors = [];
            DefinitionInput? input = null;
            try
            {
                input = string.IsNullOrWhiteSpace(Checklist) ? null : JsonSerializer.Deserialize<DefinitionInput>(Checklist, Json.Value.SerializerOptions);
                if (input is null)
                {
                    errors.Add(new FieldError("checklist", "validation.required", "This field is required."));
                }
            }
            catch (JsonException)
            {
                errors.Add(new FieldError("checklist", "validation.invalid", "The value is not valid."));
            }

            if (File is null)
            {
                errors.Add(new FieldError("file", "validation.required", "This field is required."));
            }

            if (errors.Count > 0)
            {
                return new ValidationError(errors);
            }

            byte[] content = new byte[File!.Length];
            await using Stream stream = File.OpenReadStream();
            await stream.ReadExactlyAsync(content, ct);
            return (input!, content);
        }
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    private static IResult WithETag(HttpContext http, Result<ChecklistDetails> result, Func<ChecklistDetails, IResult> ok)
    {
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        IfMatch.WriteETag(http.Response, result.Value!.Version);
        return ok(result.Value);
    }
}
