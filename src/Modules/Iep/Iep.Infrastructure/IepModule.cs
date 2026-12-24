using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Web;
using Iep.Contracts;
using Iep.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Iep.Infrastructure;

/// <summary>The Iep module's registration, discovered by the host through <see cref="ModuleDiscovery"/>: the Rooms of a
/// branch and the absences of its teachers and specialists.</summary>
internal sealed class IepModule : IModule
{
    public string Name => "Iep";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<IepDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, IepPermissions.All));
        services.AddScoped<IBranchResources, BranchResources>();
        services.AddModuleCqrs<IepDbContext>(Assembly.Load("Iep.Application"));

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(IepModule).Assembly);
}
