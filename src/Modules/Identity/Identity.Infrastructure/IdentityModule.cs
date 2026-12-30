using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using BuildingBlocks.Scope;
using BuildingBlocks.Web;
using Configuration.Contracts.Settings;
using Identity.Contracts;
using Identity.Contracts.Access;
using Identity.Contracts.Sessions;
using Identity.Domain.Users;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Auth;
using Identity.Infrastructure.Permissions;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Seeding;
using Identity.Infrastructure.Sessions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Identity.Infrastructure;

/// <summary>
/// The Identity module's registration. Discovered by the host through <see cref="ModuleDiscovery"/>; internal
/// because only <c>Identity.Contracts</c> is public.
/// </summary>
internal sealed class IdentityModule : IModule
{
    public string Name => "Identity";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<IdentityModuleDbContext>(cfg);

        // ASP.NET Core Identity's stores, hasher and password validators only: no cookies, no UI, no token
        // providers. Lockout is Masara's own (attempts and duration come from Configuration per sign-in),
        // so Identity's static lockout stays off.
        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Lockout.AllowedForNewUsers = false;
            })
            .AddEntityFrameworkStores<IdentityModuleDbContext>();

        services.AddMemoryCache();
        services.AddSingleton<AccessTokenIssuer>();
        services.AddSingleton<SessionStateCache>();
        services.AddScoped<IUserSessionState, UserSessionState>();
        services.AddScoped<SessionRevoker>();
        services.AddScoped<IdentitySeeder>();
        services.AddScoped<DemoUserSeeder>();

        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, IdentityPermissions.All));
        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(AuditPermissions.Module, AuditPermissions.All));
        services.AddSingleton<PermissionCatalog>();
        services.AddScoped<AccessStamps>();
        services.AddScoped<Users.PasswordLinks>();
        services.AddSingleton<Users.BackgroundEmails>();
        services.AddHostedService<Users.BackgroundEmailSender>();
        services.AddScoped<Users.PasswordPolicy>();
        services.AddScoped<Auth.OrganizationSettings>();
        services.AddScoped<Identity.Contracts.Users.IUserDirectory, Users.UserDirectory>();
        services.Replace(ServiceDescriptor.Scoped<BuildingBlocks.Definitions.IUserNameLookup, Users.UserNameLookup>());
        services.AddScoped<SecurityEvents.SecurityEventWriter>();

        services.AddSingleton<ISettingDefinitionProvider, IdentitySettings>();

        var application = Assembly.Load("Identity.Application");
        services.AddModuleCqrs<IdentityModuleDbContext>(application);
        services.AddModuleIntegrationEvents<IdentityModuleDbContext>(application);

        // The real scope: replaces the deny-all fallback AddModuleCqrs registers. One instance per request
        // serves both the scope questions and the middleware that initializes it.
        services.AddScoped<ScopeContext>();
        services.AddScoped<ClosedGuardianPortal>();
        services.AddScoped<Identity.Contracts.Parents.IOnlyGuardians, OnlyGuardians>();
        services.Replace(ServiceDescriptor.Scoped<IScopeContext>(sp => sp.GetRequiredService<ScopeContext>()));
        services.AddScoped<IScopeContextInitializer>(sp => sp.GetRequiredService<ScopeContext>());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IPeriodicJob>(), publicOnly: false)
            .As<IPeriodicJob>()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<Identity.Contracts.Parents.IParentAccounts>(), publicOnly: false)
            .As<Identity.Contracts.Parents.IParentAccounts>()
            .WithScopedLifetime());
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<Identity.Contracts.Users.IVisibleUsers>(), publicOnly: false)
            .As<Identity.Contracts.Users.IVisibleUsers>()
            .WithScopedLifetime());

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(IdentityModule).Assembly);

    /// <summary>After Organization: demo assignments refer to its branches.</summary>
    public int SeedOrder => 10;

    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        services.GetRequiredService<IdentitySeeder>().SeedAsync(ct);
}
