using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Erasure;
using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Conversations.Contracts;
using Conversations.Infrastructure.Persistence;
using Iep.Contracts;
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
            .AddClasses(classes => classes.AssignableTo<ISharedByHost>(), publicOnly: false)
            .AsSelfWithInterfaces()
            .WithSingletonLifetime()
            .AddClasses(classes => classes.AssignableTo<IHostedService>(), publicOnly: false)
            .As<IHostedService>()
            .WithSingletonLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IPeriodicJob>(), publicOnly: false)
            .As<IPeriodicJob>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<IOverdueConversations>(), publicOnly: false)
            .As<IOverdueConversations>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<IFamilyDoneMarks>(), publicOnly: false)
            .As<IFamilyDoneMarks>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<IReportDiscussions>(), publicOnly: false)
            .As<IReportDiscussions>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<IReportRequests>(), publicOnly: false)
            .As<IReportRequests>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<IOverdueForSupervisors>(), publicOnly: false)
            .As<IOverdueForSupervisors>()
            .WithScopedLifetime());
        // What follows on telling people of a message.
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IAfterMessageTold>(), publicOnly: false)
            .As<IAfterMessageTold>()
            .WithScopedLifetime());
        // What can end or stop the writing in a conversation.
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IWritingRule>(), publicOnly: false)
            .As<IWritingRule>()
            .WithScopedLifetime());
        // What counts as a message without being one.
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<ICountsAsMessage>(), publicOnly: false)
            .As<ICountsAsMessage>()
            .WithScopedLifetime());
        services.AddModuleIntegrationEvents<ConversationsDbContext>(application);
        services.AddStudentErasers(application);
        // Each is written with its conversation or its message. What is changed later has a time there, or in the audit entries.
        services.AddStudentLastChange<ConversationsDbContext>(new StudentFileTables(
            WithAnother: ["activity_requests", "requested_activities", "attachments", "participants", "inbox_entries", "report_discussions"]));

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(ConversationsModule).Assembly);
}
