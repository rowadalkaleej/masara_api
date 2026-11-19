using BuildingBlocks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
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
    public const string SigningKey = "integration-tests-signing-key-at-least-32-bytes-long";
    public const string Issuer = "Masara.Api";
    public const string Audience = "Masara.Client";

    private readonly PostgreSqlContainer? container =
        Environment.GetEnvironmentVariable("MASARA_TEST_CONNECTION") is { Length: > 0 }
            ? null
            : new PostgreSqlBuilder("postgres:17-alpine").Build();

    private Respawner? respawner;

    public string ConnectionString =>
        container?.GetConnectionString() ?? Environment.GetEnvironmentVariable("MASARA_TEST_CONNECTION")!;

    public async Task InitializeAsync()
    {
        if (container is not null)
        {
            await container.StartAsync();
        }

        // Force the host to start now, so migrations run before the first test.
        _ = Services;
    }

    public async Task ResetDatabaseAsync()
    {
        await using NpgsqlConnection connection = new(ConnectionString);
        await connection.OpenAsync();
        respawner ??= await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = ["shared", "identity", "organization", "configuration"],
            TablesToIgnore = ["__EFMigrationsHistory"],
        });
        await respawner.ResetAsync(connection);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("JwtSettings:Key", SigningKey);
        builder.UseSetting("JwtSettings:Issuer", Issuer);
        builder.UseSetting("JwtSettings:Audience", Audience);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting(BackgroundLoops.EnabledKey, "false");
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
