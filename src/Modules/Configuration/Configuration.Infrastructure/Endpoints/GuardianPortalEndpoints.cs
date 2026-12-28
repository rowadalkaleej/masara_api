using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Configuration.Infrastructure.Endpoints;

/// <summary>Closes the Guardian portal for every guardian and opens it again. What keeps them out is in Identity.</summary>
internal sealed class GuardianPortalEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/configuration/guardian-portal").WithTags("Configuration: Guardian portal");

        group.MapGet("/", async (IQueryHandler<GetGuardianPortalQuery, GuardianPortalDetails> h, CancellationToken ct) =>
                SettingsEndpoints.Ok(await h.HandleAsync(new GetGuardianPortalQuery(), ct)))
            .RequirePermission(ConfigurationPermissions.GuardianPortalManage)
            .WithName("Configuration.GetGuardianPortal");

        group.MapPost("/close", async ([FromBody] CloseRequest body, ICommandHandler<CloseGuardianPortalCommand, GuardianPortalDetails> h, CancellationToken ct) =>
                SettingsEndpoints.Ok(await h.HandleAsync(new CloseGuardianPortalCommand(body.NoteAr, body.NoteEn), ct)))
            .RequirePermission(ConfigurationPermissions.GuardianPortalManage)
            .WithName("Configuration.CloseGuardianPortal");

        group.MapPut("/note", async ([FromBody] NoteRequest body, ICommandHandler<ChangeGuardianPortalNoteCommand, GuardianPortalDetails> h, CancellationToken ct) =>
                SettingsEndpoints.Ok(await h.HandleAsync(new ChangeGuardianPortalNoteCommand(body.NoteAr, body.NoteEn), ct)))
            .RequirePermission(ConfigurationPermissions.GuardianPortalManage)
            .WithName("Configuration.ChangeGuardianPortalNote");

        group.MapPost("/open", async (ICommandHandler<OpenGuardianPortalCommand, GuardianPortalDetails> h, CancellationToken ct) =>
                SettingsEndpoints.Ok(await h.HandleAsync(new OpenGuardianPortalCommand(), ct)))
            .RequirePermission(ConfigurationPermissions.GuardianPortalManage)
            .WithName("Configuration.OpenGuardianPortal");

        // For guardians who cannot sign in now.
        group.MapGet("/notice", async (HttpContext http, IQueryHandler<GetGuardianPortalNoticeQuery, GuardianPortalNotice> h, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                return SettingsEndpoints.Ok(await h.HandleAsync(new GetGuardianPortalNoticeQuery(), ct));
            })
            .AllowAnonymous()
            .WithName("Configuration.GetGuardianPortalNotice");
    }

    internal sealed record CloseRequest(string? NoteAr, string? NoteEn);

    internal sealed record NoteRequest(string? NoteAr, string? NoteEn);
}
