using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Erasure;
using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Configuration.Contracts.Settings;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Students.Contracts;
using Students.Contracts.Erasure;
using Students.Infrastructure.Persistence;
using Students.Infrastructure.Seeding;

namespace Students.Infrastructure;

/// <summary>The Students module's registration (students plan), discovered by the host through
/// <see cref="ModuleDiscovery"/>.</summary>
internal sealed class StudentsModule : IModule
{
    public string Name => "Students";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<StudentsDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, StudentsPermissions.All));
        services.AddSingleton<ISettingDefinitionProvider, StudentsSettings>();

        var application = Assembly.Load("Students.Application");
        services.AddModuleCqrs<StudentsDbContext>(application);
        services.AddScoped<IDefinitionUsageProvider, StudentsUsageProvider>();
        services.AddScoped<Education.Contracts.IGradeSubjectMarks, StudentsGradeSubjectMarks>();
        services.AddScoped<Education.Contracts.ITermUsage, StudentsTermUsage>();
        // Helpers shared by the handlers (they read other modules through their contracts).
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.Where(t => !t.IsAbstract && (t.Name.EndsWith("Access", StringComparison.Ordinal) || t.Name.EndsWith("Reads", StringComparison.Ordinal)
                || t.Name.EndsWith("Writes", StringComparison.Ordinal) || t.Name.EndsWith("Sheets", StringComparison.Ordinal) || t.Name.EndsWith("Codes", StringComparison.Ordinal))), publicOnly: false)
            .AsSelf()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IStudentDirectory>(), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<ISpecialEducationSupervision>(), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<Identity.Contracts.Parents.IGuardianBranches>(), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IPeriodicJob>(), publicOnly: false)
            .As<IPeriodicJob>()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IErasureMessages>(), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());
        services.AddStudentErasers(application);
        services.AddModuleIntegrationEvents<StudentsDbContext>(application);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(StudentsModule).Assembly);

    /// <summary>After Organization, Identity and Education.</summary>
    public int SeedOrder => 30;

    /// <summary>The country and education level lists, always (they are reference data).</summary>
    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        ListSeeder.SeedAsync(services.GetRequiredService<StudentsDbContext>(), ct);
}
