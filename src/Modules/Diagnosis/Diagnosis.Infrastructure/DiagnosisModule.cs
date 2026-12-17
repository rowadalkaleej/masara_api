using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Web;
using Diagnosis.Contracts;
using Diagnosis.Infrastructure.Persistence;
using Diagnosis.Infrastructure.Seeding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Diagnosis.Infrastructure;

/// <summary>The Diagnosis module's registration (Diagnosis v2 step 1), discovered by the host through
/// <see cref="ModuleDiscovery"/>.</summary>
internal sealed class DiagnosisModule : IModule
{
    public string Name => "Diagnosis";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<DiagnosisDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, DiagnosisPermissions.All));

        var application = Assembly.Load("Diagnosis.Application");
        services.AddModuleCqrs<DiagnosisDbContext>(application);
        // Helpers shared by the handlers.
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.Where(t => !t.IsAbstract && (t.Name.EndsWith("Reads", StringComparison.Ordinal)
                || t.Name.EndsWith("Usage", StringComparison.Ordinal))), publicOnly: false)
            .AsSelf()
            .WithScopedLifetime());

        // Categories and diagnoses answer the shared definition directory, so Education checks its links by id.
        services.AddDefinitionDirectory();
        services.AddScoped<IDefinitionSource, DiagnosisDefinitionSource>();

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(DiagnosisModule).Assembly);

    /// <summary>After Education and Students.</summary>
    public int SeedOrder => 35;

    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        DiagnosisSeeder.SeedAsync(services, ct);
}
