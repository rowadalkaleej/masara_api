using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Jobs;
using BuildingBlocks.Web;
using Education.Contracts;
using Education.Contracts.Teaching;
using BuildingBlocks.Outbox;
using Education.Infrastructure.Persistence;
using Configuration.Contracts.Settings;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Organization.Contracts.Directory;
using Education.Infrastructure.Seeding;
using Education.Infrastructure.Structure;

namespace Education.Infrastructure;

/// <summary>The Education module's registration, discovered by the host through <see cref="ModuleDiscovery"/>.</summary>
internal sealed class EducationModule : IModule
{
    public string Name => "Education";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<EducationDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, EducationPermissions.All));
        services.AddSingleton<ISettingDefinitionProvider, EducationSettings>();

        var application = Assembly.Load("Education.Application");
        services.AddDefinitionDirectory();
        services.AddScoped<StructureService>();
        services.AddScoped<IDefinitionSource, EducationDefinitionSource>();
        services.AddModuleCqrs<EducationDbContext>(application);
        services.AddScoped<IDefinitionUsageProvider, EducationUsageProvider>();
        services.AddScoped<IEducationDirectory, EducationDirectory>();
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IPeriodicJob>(), publicOnly: false)
            .As<IPeriodicJob>()
            .WithScopedLifetime());
        // Teaching helpers shared by the teacher and assignment handlers (they read Identity through its contracts).
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.Where(t => t.Namespace == "Education.Application.Features.Teaching" && t.Name is "TeacherReads" or "TeachingCounts" or "AssignmentRules"), publicOnly: false)
            .AsSelf()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableToAny(typeof(ITeacherDirectory), typeof(ITeachingScope)), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());
        services.AddModuleIntegrationEvents<EducationDbContext>(application);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(EducationModule).Assembly);

    /// <summary>After Organization (the company) and Identity.</summary>
    public int SeedOrder => 20;

    /// <summary>The starter definitions (D9), once, when <c>Seed:EducationStarter</c> is true.</summary>
    public async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        if (!bool.TryParse(services.GetRequiredService<IConfiguration>()["Seed:EducationStarter"], out bool enabled) || !enabled
            || await services.GetRequiredService<ICompanyDirectory>().GetDefaultAsync(ct) is not { } company)
        {
            return;
        }

        await EducationSeeder.SeedAsync(services.GetRequiredService<EducationDbContext>(), company.Id,
            EducationStarterSeed.Items, services.GetRequiredService<TimeProvider>().GetUtcNow(), ct);
    }
}
