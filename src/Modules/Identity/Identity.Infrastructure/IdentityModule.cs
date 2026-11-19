using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Jobs;
using BuildingBlocks.Web;
using Configuration.Contracts.Settings;
using Identity.Contracts;
using Identity.Contracts.Sessions;
using Identity.Domain.Users;
using Identity.Infrastructure.Auth;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Seeding;
using Identity.Infrastructure.Sessions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
        services.AddScoped<IdentitySeeder>();

        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(Name, IdentityPermissions.All));

        services.AddSingleton<ISettingDefinitionProvider, IdentitySettings>();

        var application = Assembly.Load("Identity.Application");
        services.AddModuleCqrs<IdentityModuleDbContext>(application);
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IPeriodicJob>(), publicOnly: false)
            .As<IPeriodicJob>()
            .WithScopedLifetime());

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(IdentityModule).Assembly);

    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        services.GetRequiredService<IdentitySeeder>().SeedAsync(ct);
}
