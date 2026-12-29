using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Erasure;
using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Contracts.GuardianView;
using Diagnosis.Contracts.Sections;
using Diagnosis.Contracts.SupervisorWork;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Students.Contracts.Erasure;

namespace Diagnosis.Infrastructure;

/// <summary>The Diagnosis module's registration, discovered by the host through <see cref="ModuleDiscovery"/>. Its jobs remind
/// of reports that are expected, of review dates and of re-diagnoses that are due, and delete the files the module's retired
/// first design left behind.</summary>
internal sealed class DiagnosisModule : IModule
{
    public string Name => "Diagnosis";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<DiagnosisDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, DiagnosisPermissions.All));
        services.AddScoped<IDefinitionUsageProvider, DiagnosisUsageProvider>();
        services.AddScoped<ISectionReturnReasons, SectionReturnReasons>();
        services.AddScoped<ICareTeamDirectory, CareTeamDirectory>();
        services.AddScoped<IGuardianVisibility, GuardianVisibility>();

        var application = Assembly.Load("Diagnosis.Application");
        services.AddModuleCqrs<DiagnosisDbContext>(application);
        services.AddModuleIntegrationEvents<DiagnosisDbContext>(application);
        services.AddStudentErasers(application);
        services.AddStudentLastChange<DiagnosisDbContext>();
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IPeriodicJob>(), publicOnly: false)
            .As<IPeriodicJob>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableToAny(typeof(IApprovedDiagnosisDirectory), typeof(ISupervisorWork), typeof(ISpecialEducationStudents), typeof(IStudentDiagnoses)), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<ICatalogBasisDirectory>(), publicOnly: false)
            .As<ICatalogBasisDirectory>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.Where(t => t.Name.EndsWith("Access", StringComparison.Ordinal)
                || t.Name.EndsWith("Reads", StringComparison.Ordinal)
                || t.Name.EndsWith("Writes", StringComparison.Ordinal)), publicOnly: false)
            .AsSelf()
            .WithScopedLifetime());

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(DiagnosisModule).Assembly);
}
