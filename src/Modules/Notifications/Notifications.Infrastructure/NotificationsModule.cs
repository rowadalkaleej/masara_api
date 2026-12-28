using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Erasure;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Configuration.Contracts.Settings;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Contracts;
using Notifications.Infrastructure.Persistence;
using Notifications.Infrastructure.Seeding;
using Notifications.Infrastructure.Sending;

namespace Notifications.Infrastructure;

/// <summary>The Notifications module (students plan, notifications.md): in-app notifications, channel deliveries,
/// templates and one-time codes.</summary>
internal sealed class NotificationsModule : IModule
{
    public string Name => "Notifications";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<NotificationsDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, NotificationsPermissions.All));
        services.AddSingleton<ISettingDefinitionProvider, NotificationsSettings>();
        services.AddSingleton<IChannelSender, ConsoleSender>();

        var application = Assembly.Load("Notifications.Application");
        services.AddModuleCqrs<NotificationsDbContext>(application);
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableToAny(typeof(INotificationSender), typeof(INotificationMarks), typeof(BuildingBlocks.OneTimeCodes.IOneTimeCodeService)), publicOnly: false)
            .AsSelfWithInterfaces()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.Where(t => !t.IsAbstract && (t.Name.EndsWith("Reads", StringComparison.Ordinal) || t.Name.EndsWith("Messages", StringComparison.Ordinal))),
                publicOnly: false)
            .AsSelf()
            .WithScopedLifetime());
        services.AddModuleIntegrationEvents<NotificationsDbContext>(application);
        services.AddStudentErasers(application);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(NotificationsModule).Assembly);

    /// <summary>After Students.</summary>
    public int SeedOrder => 40;

    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        TemplateSeeder.SeedAsync(services.GetRequiredService<NotificationsDbContext>(), ct);
}
