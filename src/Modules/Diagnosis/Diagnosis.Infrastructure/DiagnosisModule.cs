using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Diagnosis.Contracts;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Diagnosis.Infrastructure;

/// <summary>The Diagnosis module's registration, discovered by the host through <see cref="ModuleDiscovery"/>. The
/// module is empty: its first design was retired and the new one is built on this shell.</summary>
internal sealed class DiagnosisModule : IModule
{
    public string Name => "Diagnosis";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<DiagnosisDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, DiagnosisPermissions.All));

        var application = Assembly.Load("Diagnosis.Application");
        services.AddModuleCqrs<DiagnosisDbContext>(application);
        services.AddModuleIntegrationEvents<DiagnosisDbContext>(application);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(DiagnosisModule).Assembly);
}
