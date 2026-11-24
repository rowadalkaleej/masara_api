using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Web;
using Catalog.Contracts;
using Catalog.Infrastructure.Persistence;
using Configuration.Contracts.Settings;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Organization.Contracts.Directory;
using Catalog.Infrastructure.Seeding;

namespace Catalog.Infrastructure;

/// <summary>The Catalog module's registration, discovered by the host through <see cref="ModuleDiscovery"/>.</summary>
internal sealed class CatalogModule : IModule
{
    public string Name => "Catalog";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<CatalogDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, CatalogPermissions.All));
        services.AddSingleton<ISettingDefinitionProvider, CatalogSettings>();

        var application = Assembly.Load("Catalog.Application");
        services.AddModuleDefinitions<CatalogDefinitions, CatalogDbContext>(CatalogDefinitions.Registry, application);
        services.AddModuleCqrs<CatalogDbContext>(application);
        services.AddScoped<IDefinitionUsageProvider, CatalogUsageProvider>();
        services.AddScoped<Contracts.Services.IBranchServiceDirectory, BranchServiceDirectory>();

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(CatalogModule).Assembly);

    /// <summary>After Organization (the company) and Identity.</summary>
    public int SeedOrder => 20;

    /// <summary>The starter definitions (D9), once, when <c>Seed:CatalogStarter</c> is true.</summary>
    public async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        if (!bool.TryParse(services.GetRequiredService<IConfiguration>()["Seed:CatalogStarter"], out bool enabled) || !enabled
            || await services.GetRequiredService<ICompanyDirectory>().GetDefaultAsync(ct) is not { } company)
        {
            return;
        }

        await DefinitionSeeder.SeedAsync(services.GetRequiredService<CatalogDbContext>(), CatalogDefinitions.Registry, company.Id,
            CatalogStarterSeed.Items, services.GetRequiredService<TimeProvider>().GetUtcNow(), ct);
    }
}
