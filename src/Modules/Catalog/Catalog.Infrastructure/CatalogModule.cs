using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Erasure;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Catalog.Contracts;
using Catalog.Infrastructure.Persistence;
using Configuration.Contracts.Settings;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Organization.Contracts.Directory;
using Catalog.Infrastructure.Seeding;

namespace Catalog.Infrastructure;

/// <summary>The Catalog module's registration, discovered by the host through <see cref="ModuleDiscovery"/>.</summary>
internal sealed class CatalogModule : IModule
{
    public string Name => "Catalog";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<CatalogDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, CatalogPermissions.All));
        services.AddSingleton<ISettingDefinitionProvider, CatalogSettings>();

        var application = Assembly.Load("Catalog.Application");
        services.AddModuleDefinitions<CatalogDefinitions, CatalogDbContext>(CatalogDefinitions.Registry, application);
        services.AddModuleCqrs<CatalogDbContext>(application);
        services.AddModuleIntegrationEvents<CatalogDbContext>(application);
        services.AddStudentErasers(application);
        services.AddScoped<IDefinitionUsageProvider, CatalogUsageProvider>();
        services.AddScoped<Contracts.Services.IBranchServiceDirectory, BranchServiceDirectory>();
        services.AddScoped<Contracts.MedicalDiagnoses.IMedicalDiagnosisDirectory, MedicalDiagnosisDirectory>();
        services.AddScoped<Contracts.Offer.IPickedEntryDirectory, PickedEntryDirectory>();
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableToAny(
                typeof(Contracts.Offer.IRequiredSpecializationDirectory), typeof(Contracts.Offer.IOfferDirectory),
                typeof(Contracts.Checklists.IChecklistDirectory), typeof(Contracts.Rating.IRatingScaleDirectory),
                typeof(Contracts.IepTemplates.IIepTemplateDirectory), typeof(Contracts.Objectives.ISkillItemDirectory),
                typeof(Contracts.SessionForms.ISessionFormDirectory)), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(CatalogModule).Assembly);

    /// <summary>After Organization, Identity and Education, whose subjects the Academic goals name.</summary>
    public int SeedOrder => 21;

    /// <summary>The rating meanings, the shared default session form and the standard IEP template, once, always: nobody can add
    /// them by hand. The starter definitions (D9), once, when <c>Seed:CatalogStarter</c> is true.</summary>
    public async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        await DefinitionSeeder.SeedAsync(services.GetRequiredService<CatalogDbContext>(), CatalogDefinitions.Registry,
            [.. SkillCatalogSeed.RatingMeanings, SessionFormSeed.SharedDefault, IepTemplateSeed.Standard], services.GetRequiredService<TimeProvider>().GetUtcNow(), ct);
        await SessionFormSeed.PublishAsync(services.GetRequiredService<CatalogDbContext>(), services.GetRequiredService<TimeProvider>().GetUtcNow(), ct);

        if (!bool.TryParse(services.GetRequiredService<IConfiguration>()["Seed:CatalogStarter"], out bool enabled) || !enabled)
        {
            return;
        }

        IReadOnlyList<SeedDefinition> objectives = await ObjectiveCatalogSeed.ItemsAsync(services.GetRequiredService<IDefinitionDirectory>(), ct);
        await DefinitionSeeder.SeedAsync(services.GetRequiredService<CatalogDbContext>(), CatalogDefinitions.Registry,
            [.. CatalogStarterSeed.Items, .. MedicalCatalogSeed.Items, .. SkillCatalogSeed.Items, .. ServiceCatalogSeed.Items, .. objectives], services.GetRequiredService<TimeProvider>().GetUtcNow(), ct);
        await ChecklistSeed.SeedAsync(services, ct);
    }
}
