using Microsoft.EntityFrameworkCore;
using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Configuration.Contracts.Settings;
using Diagnosis.Contracts;
using Diagnosis.Infrastructure.Persistence;
using Diagnosis.Infrastructure.Seeding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Diagnosis.Infrastructure;

/// <summary>The Diagnosis module's registration (diagnosis plan), discovered by the host through
/// <see cref="ModuleDiscovery"/>.</summary>
internal sealed class DiagnosisModule : IModule
{
    public string Name => "Diagnosis";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        // Definitions and records auto-include several child tables: split them so one query does not multiply rows.
        services.AddModuleDbContext<DiagnosisDbContext>(cfg, o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, DiagnosisPermissions.All));
        services.AddSingleton<ISettingDefinitionProvider, DiagnosisSettings>();

        var application = Assembly.Load("Diagnosis.Application");
        services.AddModuleCqrs<DiagnosisDbContext>(application);
        // Helpers shared by the handlers (they read other modules through their contracts).
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.Where(t => !t.IsAbstract && (t.Name.EndsWith("Access", StringComparison.Ordinal) || t.Name.EndsWith("Reads", StringComparison.Ordinal)
                || t.Name.EndsWith("Writes", StringComparison.Ordinal))), publicOnly: false)
            .AsSelf()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IEvaluationReader>(), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IPeriodicJob>(), publicOnly: false)
            .As<IPeriodicJob>()
            .WithScopedLifetime());
        services.AddModuleIntegrationEvents<DiagnosisDbContext>(application);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(DiagnosisModule).Assembly);

    /// <summary>After Catalog (the metrics are Catalog skills) and Students.</summary>
    public int SeedOrder => 35;

    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        DiagnosisSeeder.SeedAsync(services, ct);
}
