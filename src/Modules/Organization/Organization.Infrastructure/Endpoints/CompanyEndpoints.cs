using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Organization.Contracts;
using Organization.Contracts.Companies;
using SharedKernel;

namespace Organization.Infrastructure.Endpoints;

/// <summary>The company profile (BR-ORG-001): a public name and logo for the sign-in page (decision D3), the
/// full profile for <c>organization.company.view</c>, edits for <c>.update</c>.</summary>
internal sealed class CompanyEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/organization/company").WithTags("Organization: company");

        group.MapGet("/public", async (HttpContext http, IQueryHandler<GetPublicCompanyQuery, PublicCompany> h, CancellationToken ct) =>
            {
                Result<PublicCompany> result = await h.HandleAsync(new GetPublicCompanyQuery(), ct);
                http.Response.Headers.CacheControl = "no-cache";
                return EndpointResults.Ok(result);
            })
            .AllowAnonymous()
            .WithName("Organization.GetPublicCompany");

        group.MapGet("/logo", async (HttpContext http, IQueryHandler<GetCompanyLogoQuery, LogoFile> h, CancellationToken ct) =>
                EndpointResults.Image(http, await h.HandleAsync(new GetCompanyLogoQuery(), ct), "public", 300))
            .AllowAnonymous()
            .WithName("Organization.GetCompanyLogo");

        group.MapGet("/", async (HttpContext http, IQueryHandler<GetCompanyQuery, CompanyDetails> h, CancellationToken ct) =>
                EndpointResults.OkWithETag(http, await h.HandleAsync(new GetCompanyQuery(), ct), c => c.Version))
            .RequirePermission(OrganizationPermissions.CompanyView)
            .WithName("Organization.GetCompany");

        group.MapPut("/", async (HttpContext http, [FromBody] UpdateCompanyRequest body, ICommandHandler<UpdateCompanyCommand, CompanyDetails> h, CancellationToken ct) =>
                EndpointResults.OkWithETag(http, await h.HandleAsync(new UpdateCompanyCommand(
                    body.NameAr ?? string.Empty, body.NameEn ?? string.Empty, body.Email, body.PhoneNumber, body.Address,
                    IfMatch.Read(http.Request)), ct), c => c.Version))
            .RequirePermission(OrganizationPermissions.CompanyUpdate)
            .WithName("Organization.UpdateCompany");

        group.MapPost("/logo", SetLogoAsync)
            .RequirePermission(OrganizationPermissions.CompanyUpdate)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(LogoLimits.MaxBytes + 64 * 1024))
            .WithName("Organization.SetCompanyLogo");

        group.MapDelete("/logo", async (ICommandHandler<RemoveCompanyLogoCommand, CompanyDetails> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new RemoveCompanyLogoCommand(), ct)))
            .RequirePermission(OrganizationPermissions.CompanyUpdate)
            .WithName("Organization.RemoveCompanyLogo");

        group.MapPost("/status", async ([FromBody] SetStatusRequest body, ICommandHandler<SetCompanyStatusCommand, CompanyDetails> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new SetCompanyStatusCommand(body.IsActive), ct)))
            .RequirePermission(OrganizationPermissions.CompanyManageStatus)
            .WithName("Organization.SetCompanyStatus");
    }

    internal sealed record UpdateCompanyRequest(string? NameAr, string? NameEn, string? Email, string? PhoneNumber, string? Address);

    internal sealed record SetStatusRequest(bool IsActive);

    /// <summary>Multipart form with one file field named <c>file</c>.</summary>
    private static async Task<IResult> SetLogoAsync(
        IFormFile? file,
        [FromServices] ICommandHandler<SetCompanyLogoCommand, CompanyDetails> handler,
        CancellationToken ct)
    {
        Result<byte[]> content = await EndpointResults.ReadImageAsync(file, ct);
        return content.IsFailure
            ? content.ToProblem()
            : EndpointResults.Ok(await handler.HandleAsync(new SetCompanyLogoCommand(content.Value!), ct));
    }
}
