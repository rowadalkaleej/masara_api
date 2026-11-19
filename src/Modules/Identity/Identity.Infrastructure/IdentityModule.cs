using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Web;
using Configuration.Contracts.Settings;
using Identity.Contracts;
using Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Identity.Infrastructure;

/// <summary>
/// The Identity module's registration. Discovered by the host through <see cref="ModuleDiscovery"/>; internal
/// because only <c>Identity.Contracts</c> is public.
/// </summary>
internal sealed class IdentityModule : IModule
{
    public string Name => "Identity";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<IdentityModuleDbContext>(cfg);

        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, IdentityPermissions.All));

        services.AddSingleton<ISettingDefinitionProvider, IdentitySettings>();

        services.AddModuleCqrs<IdentityModuleDbContext>(Assembly.Load("Identity.Application"));

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(IdentityModule).Assembly);
}
