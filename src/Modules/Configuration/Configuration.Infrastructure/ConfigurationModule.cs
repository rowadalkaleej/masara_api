using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Web;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Configuration.Infrastructure.Persistence;
using Configuration.Infrastructure.Seeding;
using Configuration.Infrastructure.Settings;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Configuration.Infrastructure;

/// <summary>
/// The Configuration module's registration. Discovered by the host through <see cref="ModuleDiscovery"/>; internal
/// because only <c>Configuration.Contracts</c> is public.
/// </summary>
internal sealed class ConfigurationModule : IModule
{
    public string Name => "Configuration";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<ConfigurationDbContext>(cfg);

        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, ConfigurationPermissions.All));

        services.AddMemoryCache();
        services.AddSingleton<ISettingDefinitionProvider, ConfigurationSettings>();
        services.AddSingleton<SettingCatalog>();
        services.AddSingleton<SettingsCache>();
        services.AddScoped<ISettingsReader, StoredSettingsReader>();
        services.AddScoped<GuardianPortal>();
        services.AddScoped<IGuardianPortal>(sp => sp.GetRequiredService<GuardianPortal>());
        services.AddScoped<DefinitionSync>();

        services.AddModuleCqrs<ConfigurationDbContext>(Assembly.Load("Configuration.Application"));

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(ConfigurationModule).Assembly);

    /// <summary>Before Identity (10), whose seeding may read settings.</summary>
    public int SeedOrder => 5;

    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        services.GetRequiredService<DefinitionSync>().SyncAsync(ct);
}
