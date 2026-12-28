using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Web;
using Integration.Tests.Conversations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Respawn;
using Testcontainers.PostgreSql;

namespace Integration.Tests;

/// <summary>
/// Boots the real host in-process against a real PostgreSQL: a Testcontainers container started once for
/// the whole test run (the <see cref="ApiCollection"/>), or the database named by
/// <c>MASARA_TEST_CONNECTION</c> when set (for machines without Docker). Migrations are applied by the host
/// itself at start-up (Development has <c>Database:MigrateOnStartup</c>). Background loops are off so
/// nothing polls the database between tests; <see cref="ResetDatabaseAsync"/> empties every table.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string PostgresImage = "postgres:17-alpine";
    public const string SigningKey = "integration-tests-signing-key-at-least-32-bytes-long";
    public const string Issuer = "Masara.Api";
    public const string Audience = "Masara.Client";
    public const string AdminEmail = "admin@masara.test";
    public const string AdminPassword = "Admin#2026-pass";
    public const string DemoPassword = "Demo#2026-pass";
    public const string Ahmed = "ahmed@demo.masara.local";
    public const string Sara = "sara@demo.masara.local";
    public const string Mohamed = "mohamed@demo.masara.local";
    public const string Hessa = "hessa@demo.masara.local";

    /// <summary>The host's clock. Tests move it (lockout, expiry); <see cref="ResetDatabaseAsync"/> puts it
    /// back to the real time, because the JWT handler validates lifetimes against the real clock.</summary>
    public MutableClock Clock { get; } = new();

    /// <summary>Every email the host sent since the last <see cref="ResetDatabaseAsync"/>.</summary>
    public CapturingEmailSender Emails { get; } = new();

    /// <summary>The console sender's output (SMS, WhatsApp and notification emails, one-time codes).</summary>
    public ConsoleMessages Console { get; } = new();

    /// <summary>The live connections this host, and those made from it, have not finished with.</summary>
    public LiveRequests LiveRequests { get; } = new();

    /// <summary>The files the host stores. Each process has its own folder, so runs at the same time share none.</summary>
    public string FilesFolder { get; } = Path.Combine(Path.GetTempPath(), $"masara-integration-files-{Environment.ProcessId}");

    /// <summary>The erasure ledger of this host, and of those made from it.</summary>
    public string LedgerFolder => Path.Combine(LedgerRoot, "erasure-ledger");

    private string LedgerRoot => FilesFolder + "-ledger";

    private readonly PostgreSqlContainer? container =
        Environment.GetEnvironmentVariable("MASARA_TEST_CONNECTION") is { Length: > 0 }
            ? null
            : new PostgreSqlBuilder(PostgresImage).Build();

    private Respawner? respawner;

    public string ConnectionString =>
        container?.GetConnectionString() ?? Environment.GetEnvironmentVariable("MASARA_TEST_CONNECTION")!;

    public async Task InitializeAsync()
    {
        if (container is not null)
        {
            await container.StartAsync();
        }

        EmptyLedger();
        // Force the host to start now, so migrations run before the first test.
        _ = Services;

        // Serilog's static logger belongs to the host built last and closes with it. A sender first made after a test
        // stopped a host of its own would write nowhere, so this host's are made now.
        using IServiceScope scope = Services.CreateScope();
        _ = scope.ServiceProvider.GetRequiredService<global::Notifications.Contracts.INotificationSender>();
    }

    public async Task ResetDatabaseAsync()
    {
        await using NpgsqlConnection connection = new(ConnectionString);
        await connection.OpenAsync();
        respawner ??= await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = ["shared", "identity", "organization", "configuration", "catalog", "education", "students", "diagnosis", "notifications", "iep", "conversations"],
            TablesToIgnore = ["__EFMigrationsHistory"],
        });
        await respawner.ResetAsync(connection);
        EmptyLedger();
        Clock.Reset();
        Emails.Clear();
        Console.Clear();
        await SeedAsync();
    }

    /// <summary>Runs every module's idempotent seeding again (the platform administrator, from B2 the system
    /// roles), as the host does at start-up.</summary>
    public async Task SeedAsync()
    {
        IReadOnlyList<IModule> modules = ModuleDiscovery.DiscoverModules(
        [
            Assembly.Load("Identity.Infrastructure"),
            Assembly.Load("Organization.Infrastructure"),
            Assembly.Load("Configuration.Infrastructure"),
            Assembly.Load("Catalog.Infrastructure"),
            Assembly.Load("Education.Infrastructure"),
            Assembly.Load("Students.Infrastructure"),
            Assembly.Load("Diagnosis.Infrastructure"),
            Assembly.Load("Notifications.Infrastructure"),
            Assembly.Load("Iep.Infrastructure"),
            Assembly.Load("Conversations.Infrastructure"),
        ]);
        using IServiceScope scope = Services.CreateScope();
        foreach (IModule module in modules.OrderBy(m => m.SeedOrder))
        {
            await module.SeedAsync(scope.ServiceProvider);
        }
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        if (container is not null)
        {
            await container.DisposeAsync();
        }

        try
        {
            Directory.Delete(LedgerRoot, recursive: true);
            Directory.Delete(FilesFolder, recursive: true);
        }
        catch (IOException)
        {
            // No test stored a file, or Windows still holds one. The temp folder may keep it: the tests are not wrong.
        }
    }

    /// <summary>Empty, but there: a database of an earlier run remembers that it had one.</summary>
    private void EmptyLedger()
    {
        Directory.CreateDirectory(LedgerFolder);
        Array.ForEach(Directory.GetFiles(LedgerFolder), File.Delete);
    }

    private static bool IsWithin(DateTime? from, DateTime? until, DateTime now) => (from is null || from <= now) && now < until;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("JwtSettings:Key", SigningKey);
        builder.UseSetting("JwtSettings:Issuer", Issuer);
        builder.UseSetting("JwtSettings:Audience", Audience);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting(BackgroundLoops.EnabledKey, "false");
        builder.UseSetting("Files:Local:Root", FilesFolder);
        builder.UseSetting("ErasureLedger:Root", LedgerRoot);
        builder.UseSetting("MASARA_SEED_ADMIN_EMAIL", AdminEmail);
        builder.UseSetting("MASARA_SEED_ADMIN_PASSWORD", AdminPassword);
        builder.UseSetting("MASARA_SEED_DEMO_PASSWORD", DemoPassword);
        // Tests build their own definitions; StarterSeedTests runs the starter seed explicitly.
        builder.UseSetting("Seed:CatalogStarter", "false");
        builder.UseSetting("Seed:EducationStarter", "false");
        // Every test signs in from the same address; the rate-limit test sets its own low limit.
        builder.UseSetting("RateLimiting:AuthLogin:PermitLimit", "100000");
        // Only warnings and errors go to the console. `dotnet test` keeps all that is printed for its file with the results, and above
        // about 1 GB, which every SQL command soon makes, it writes no file and says nothing of it.
        builder.UseSetting("Serilog:WriteTo:0:Args:restrictedToMinimumLevel", "Warning");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IStartupFilter>(LiveRequests);
            // Tokens are issued by the test clock but checked against the real one. One issued after a test moved the
            // clock on is good too, so a test can sign in again long after.
            services.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme,
                options => options.TokenValidationParameters.LifetimeValidator = (from, until, _, _) =>
                    IsWithin(from, until, DateTime.UtcNow) || IsWithin(from, until, Clock.GetUtcNow().UtcDateTime));
            services.AddSingleton<BuildingBlocks.Email.IEmailSender>(Emails);
            // This one would print everything again, whatever its level: Serilog hands it all to the providers.
            services.Remove(services.Single(s => s.ImplementationType == typeof(Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider)));
            services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(Console);
            services.AddSingleton<global::Configuration.Contracts.Settings.ISettingDefinitionProvider, TestSettings>();
        });
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
