using System.Text.Json;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Configuration.Infrastructure.Endpoints;

/// <summary>The settings screens (BR-CFG-001…006) and the web shell's effective settings. The branch routes are
/// scope checked by the pipeline: a branch the caller cannot reach answers 404.</summary>
internal sealed class SettingsEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/configuration").WithTags("Configuration: settings");

        group.MapGet("/categories", async (IQueryHandler<ListCategoriesQuery, IReadOnlyList<SettingCategoryItem>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListCategoriesQuery(), ct)))
            .RequirePermission(ConfigurationPermissions.SettingsView)
            .WithName("Configuration.ListCategories");

        group.MapGet("/settings/global", async (IQueryHandler<ListSettingsQuery, IReadOnlyList<SettingRow>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListSettingsQuery(SettingLevel.Global), ct)))
            .RequirePermission(ConfigurationPermissions.SettingsUpdateGlobal)
            .WithName("Configuration.ListGlobalSettings");

        group.MapGet("/settings/company", async (IQueryHandler<ListSettingsQuery, IReadOnlyList<SettingRow>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListSettingsQuery(SettingLevel.Company), ct)))
            .RequirePermission(ConfigurationPermissions.SettingsView)
            .WithName("Configuration.ListCompanySettings");

        group.MapGet("/settings/branches/{branchId:guid}", async (Guid branchId, IQueryHandler<ListBranchSettingsQuery, IReadOnlyList<SettingRow>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListBranchSettingsQuery(branchId), ct)))
            .RequireBranchPermission(ConfigurationPermissions.SettingsView)
            .WithName("Configuration.ListBranchSettings");

        group.MapGet("/settings/effective", async (HttpContext http, IQueryHandler<GetEffectiveSettingsQuery, IReadOnlyDictionary<string, JsonElement>> h, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                return Ok(await h.HandleAsync(new GetEffectiveSettingsQuery(), ct));
            })
            .RequireAuthorization()
            .WithName("Configuration.GetEffectiveSettings");

        group.MapGet("/settings/public", async (HttpContext http, IQueryHandler<GetPublicSettingsQuery, IReadOnlyDictionary<string, JsonElement>> h, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-cache";
                return Ok(await h.HandleAsync(new GetPublicSettingsQuery(), ct));
            })
            .AllowAnonymous()
            .WithName("Configuration.GetPublicSettings");

        group.MapPut("/settings/{key}/global", async (string key, HttpContext http, [FromBody] SettingValueRequest body,
                ICommandHandler<SetSettingCommand, SettingRow> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new SetSettingCommand(key, SettingLevel.Global, body.Value, IfMatch.Read(http.Request)), ct)))
            .RequirePermission(ConfigurationPermissions.SettingsUpdateGlobal)
            .WithName("Configuration.SetGlobalSetting");

        group.MapPut("/settings/{key}/company", async (string key, HttpContext http, [FromBody] SettingValueRequest body,
                ICommandHandler<SetSettingCommand, SettingRow> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new SetSettingCommand(key, SettingLevel.Company, body.Value, IfMatch.Read(http.Request)), ct)))
            .RequirePermission(ConfigurationPermissions.SettingsUpdateCompany)
            .WithName("Configuration.SetCompanySetting");

        group.MapDelete("/settings/{key}/company", async (string key, HttpContext http, ICommandHandler<RemoveSettingCommand, SettingRow> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new RemoveSettingCommand(key, SettingLevel.Company), ct)))
            .RequirePermission(ConfigurationPermissions.SettingsUpdateCompany)
            .WithName("Configuration.RemoveCompanySetting");

        group.MapPut("/settings/{key}/branches/{branchId:guid}", async (string key, Guid branchId, HttpContext http, [FromBody] SettingValueRequest body,
                ICommandHandler<SetBranchSettingCommand, SettingRow> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new SetBranchSettingCommand(key, branchId, body.Value, IfMatch.Read(http.Request)), ct)))
            .RequireBranchPermission(ConfigurationPermissions.SettingsManageBranchOverrides)
            .WithName("Configuration.SetBranchSetting");

        group.MapDelete("/settings/{key}/branches/{branchId:guid}", async (string key, Guid branchId, HttpContext http,
                ICommandHandler<RemoveBranchSettingCommand, SettingRow> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new RemoveBranchSettingCommand(key, branchId), ct)))
            .RequireBranchPermission(ConfigurationPermissions.SettingsManageBranchOverrides)
            .WithName("Configuration.RemoveBranchSetting");

        group.MapGet("/history", async (
                string? key, string? category, string? level, Guid? branchId, Guid? userId,
                DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize,
                IQueryHandler<ListSettingHistoryQuery, PageResponse<SettingChangeItem>> h, CancellationToken ct) =>
            {
                if (!TryParse(category, out SettingCategory? parsedCategory) || !TryParse(level, out SettingLevel? parsedLevel))
                {
                    return Result.Failure(new ValidationError([new FieldError(
                        parsedCategory is null && category is not null ? "category" : "level", "validation.invalid", "Unknown value.")])).ToProblem();
                }

                return Ok(await h.HandleAsync(new ListSettingHistoryQuery(
                    key, parsedCategory, parsedLevel, branchId, userId, from, to, page ?? 1, pageSize ?? 50), ct));
            })
            .RequirePermission(ConfigurationPermissions.HistoryView)
            .WithName("Configuration.ListSettingHistory");
    }

    /// <summary>An optional enum filter, by name in any case (<c>security</c>, <c>branch</c>).</summary>
    private static bool TryParse<TEnum>(string? text, out TEnum? value)
        where TEnum : struct, Enum
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (Enum.TryParse(text, ignoreCase: true, out TEnum parsed) && Enum.IsDefined(parsed) && !int.TryParse(text, out _))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    /// <summary><c>{ "value": … }</c>; the value's JSON type must match the setting's type.</summary>
    internal sealed record SettingValueRequest(JsonElement Value);

    private static IResult WithETag(HttpContext http, Result<SettingRow> result)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, result.Value!.Version);
        }

        return Ok(result);
    }

    internal static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
}
