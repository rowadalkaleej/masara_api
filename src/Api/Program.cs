using System.Reflection;
using Api;
using BuildingBlocks;
using BuildingBlocks.Web;
using Scalar.AspNetCore;
using Serilog;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// writeToProviders: true forwards events to any other registered ILoggerProvider (tests register one to
// capture SQL), instead of Serilog silently replacing them.
builder.Host.UseSerilog(
    (context, loggerConfig) => loggerConfig.ReadFrom.Configuration(context.Configuration),
    writeToProviders: true);

builder.Services.AddApi(builder.Configuration, builder.Environment);

// Loaded by assembly NAME, never by referencing a type: every IModule implementation is internal (only
// *.Contracts is public). The composition root is the only place that sees every module. Add a module
// here, in Api.csproj, and in ModuleDependencyOrder.
Assembly[] moduleAssemblies =
[
    Assembly.Load("Identity.Infrastructure"),
    Assembly.Load("Organization.Infrastructure"),
    Assembly.Load("Configuration.Infrastructure"),
];
IReadOnlyList<IModule> modules = ModuleDiscovery.DiscoverModules(moduleAssemblies);

foreach (IModule module in modules)
{
    module.Register(builder.Services, builder.Configuration);
}

WebApplication app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // Anonymous explicitly, because the fallback policy would otherwise put the docs behind a login.
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference().AllowAnonymous();
}

// First, so everything after it (rate limits included) sees the real client IP. Only proxies named in
// ForwardedHeaders:KnownProxies / :KnownNetworks are trusted (see DI.cs).
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseCors(CorsPolicies.Default);
app.UseHttpsRedirection();
// Authentication before rate limiting, so session-keyed policies can partition by user. Identity adds its
// session check and active-branch validation between authentication and authorization (B1, B3).
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseSerilogRequestLogging();

// Anonymous on purpose: load balancers and orchestrators probe it without credentials.
app.MapHealthChecks("/health").AllowAnonymous();

// Minimal authenticated "who am I", and a protected route for the host smoke test.
app.MapGet("/api/me", (ICurrentUser currentUser) => Results.Ok(new { currentUser.UserId, currentUser.SessionId }))
    .RequireAuthorization();

foreach (IModule module in modules)
{
    module.MapEndpoints(app);
}

if (app.Configuration.GetValue<bool>(DatabaseMigrator.EnabledKey))
{
    await DatabaseMigrator.MigrateAsync(app.Services);
}

// Idempotent by contract (see IModule.SeedAsync), so safe on every startup.
using (IServiceScope seedScope = app.Services.CreateScope())
{
    foreach (IModule module in modules)
    {
        await module.SeedAsync(seedScope.ServiceProvider);
    }
}

await app.RunAsync();

// Exposes the generated entry-point class to WebApplicationFactory<Program> in Integration.Tests.
#pragma warning disable CA1050
public partial class Program;
#pragma warning restore CA1050
