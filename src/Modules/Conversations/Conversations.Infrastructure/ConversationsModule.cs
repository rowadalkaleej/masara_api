using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Conversations.Contracts;
using Conversations.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Conversations.Infrastructure;

/// <summary>The Conversations module: a core (conversation, participants, messages and their notifications) and, on top
/// of it, the kinds, the branch inbox and the status rule.</summary>
internal sealed class ConversationsModule : IModule
{
    public string Name => "Conversations";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<ConversationsDbContext>(cfg);
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, ConversationsPermissions.All));

        var application = Assembly.Load("Conversations.Application");
        services.AddModuleCqrs<ConversationsDbContext>(application);
        // Helpers shared by the handlers.
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.Where(t => !t.IsAbstract && (t.Name.EndsWith("Access", StringComparison.Ordinal)
                || t.Name.EndsWith("Reads", StringComparison.Ordinal) || t.Name.EndsWith("Writes", StringComparison.Ordinal))), publicOnly: false)
            .AsSelf()
            .WithScopedLifetime());
        // The participant sources, each found by the key stored on the participants.
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.Where(t => !t.IsAbstract && t.Name.EndsWith("Source", StringComparison.Ordinal)), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());
        // What the live connections share for the life of the host, and the loop that looks after them.
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.Where(t => !t.IsAbstract && (t.Name.EndsWith("Connections", StringComparison.Ordinal)
                || t.Name.EndsWith("State", StringComparison.Ordinal))), publicOnly: false)
            .AsSelfWithInterfaces()
            .WithSingletonLifetime()
            .AddClasses(classes => classes.AssignableTo<IHostedService>(), publicOnly: false)
            .As<IHostedService>()
            .WithSingletonLifetime());
        services.AddModuleIntegrationEvents<ConversationsDbContext>(application);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(ConversationsModule).Assembly);
}
