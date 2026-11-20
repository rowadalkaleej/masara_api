using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Web;
using Organization.Contracts;
using Organization.Contracts.Directory;
using Organization.Infrastructure.Directory;
using Organization.Infrastructure.Persistence;
using Organization.Infrastructure.Seeding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Organization.Infrastructure;

/// <summary>
/// The Organization module's registration. Discovered by the host through <see cref="ModuleDiscovery"/>; internal
/// because only <c>Organization.Contracts</c> is public.
/// </summary>
internal sealed class OrganizationModule : IModule
{
    public string Name => "Organization";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<OrganizationDbContext>(cfg);

        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, OrganizationPermissions.All));
        services.AddScoped<IBranchDirectory, BranchDirectory>();
        services.AddScoped<ICompanyDirectory, CompanyDirectory>();
        services.AddScoped<OrganizationSeeder>();

        services.AddModuleCqrs<OrganizationDbContext>(Assembly.Load("Organization.Application"));

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(OrganizationModule).Assembly);

    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        services.GetRequiredService<OrganizationSeeder>().SeedAsync(ct);
}
