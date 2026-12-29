using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Erasure;
using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Catalog.Contracts.SessionForms;
using Diagnosis.Contracts.Sections;
using Iep.Contracts;
using Iep.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Iep.Infrastructure;

/// <summary>The Iep module's registration, discovered by the host through <see cref="ModuleDiscovery"/>: the IEPs of the
/// students, the Rooms of a branch, the absences of its teachers and specialists and its Class Schedules.</summary>
internal sealed class IepModule : IModule
{
    public string Name => "Iep";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<IepDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, IepPermissions.All));
        services.AddScoped<IBranchResources, BranchResources>();
        services.AddScoped<IFamilyActivities, FamilyActivities>();
        services.AddScoped<IProgressReports, ProgressReports>();
        services.AddScoped<IDefinitionUsageProvider, IepUsageProvider>();
        services.AddScoped<ISessionFormUsage, SessionFormUsage>();

        var application = Assembly.Load("Iep.Application");
        services.AddModuleCqrs<IepDbContext>(application);
        services.AddModuleIntegrationEvents<IepDbContext>(application);
        services.AddStudentErasers(application);
        // The kept medical support is written by the erasure of the rest, and the Students module keeps the day of that.
        services.AddStudentLastChange<IepDbContext>(new StudentFileTables(WithAnother: ["kept_medical_support"]));
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IPeriodicJob>(), publicOnly: false)
            .As<IPeriodicJob>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<ISessionResultsOfItems>(), publicOnly: false)
            .As<ISessionResultsOfItems>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.Where(t => t.Name.EndsWith("Access", StringComparison.Ordinal)
                || t.Name.EndsWith("Checks", StringComparison.Ordinal)
                || t.Name.EndsWith("Reads", StringComparison.Ordinal)
                || t.Name.EndsWith("Writes", StringComparison.Ordinal)), publicOnly: false)
            .AsSelf()
            .WithScopedLifetime());

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(IepModule).Assembly);
}
