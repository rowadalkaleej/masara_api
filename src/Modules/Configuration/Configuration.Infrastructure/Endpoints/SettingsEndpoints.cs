using System.Text.Json;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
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
            .RequirePermission(ConfigurationPermissions.SettingsView)
            .WithName("Configuration.ListBranchSettings");

        group.MapGet("/settings/effective", async (HttpContext http, IQueryHandler<GetEffectiveSettingsQuery, IReadOnlyDictionary<string, JsonElement>> h, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                return Ok(await h.HandleAsync(new GetEffectiveSettingsQuery(), ct));
            })
            .RequireAuthorization()
            .WithName("Configuration.GetEffectiveSettings");
    }

    internal static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
}
