using BuildingBlocks;
using Integration.Tests.Acceptance;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Identity;

/// <summary>The migration that gives the sign-ins their own table takes along what was there, both ways: a locked account
/// stays locked. It runs on a database of the test's own, so the schema of the shared one is never touched.</summary>
public sealed class SignInsUpgradeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Before = "20261225162201_SessionLastActivity";

    [Fact]
    public async Task TheLockoutsAndLastSignIns_GoAlong()
    {
        const string expected = "3|2027-01-02 03:04:05|2026-12-01 08:00:00,0";
        string name = "upgrade_" + Guid.NewGuid().ToString("N");
        string connection = new NpgsqlConnectionStringBuilder(Factory.ConnectionString) { Database = name, Pooling = false }.ConnectionString;
        await Factory.ExecuteAsync($"create database {name}");
        try
        {
            using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection", connection));
            await using AsyncServiceScope services = host.Services.CreateAsyncScope();
            DbContext identity = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
                .Single(c => c.Model.GetDefaultSchema() == "identity");
            IMigrator migrator = identity.GetService<IMigrator>();

            // The host has migrated to the last one and added its demo users, which are not looked at.
            await migrator.MigrateAsync(Before);
            await identity.Database.ExecuteSqlRawAsync("""
                insert into identity.users ("Id", "FullName", "Email", "NormalizedEmail", "UserName", "NormalizedUserName", "EmailConfirmed",
                    "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "IsActive", "MustChangePassword", "AccessStamp", "SecurityStamp",
                    "ConcurrencyStamp", "CreatedAt", "AccessFailedCount", "LockoutEnd", "LastSignInAt")
                select id::uuid, 'n', id, id, id, id, true, false, false, true, true, false, gen_random_uuid(), 's', 'c', now(), failed, locked, last
                from (values
                    ('00000000-0000-0000-0000-000000000001', 3, '2027-01-02 03:04:05Z'::timestamptz, '2026-12-01 08:00:00Z'::timestamptz),
                    ('00000000-0000-0000-0000-000000000002', 0, null, null)) v (id, failed, locked, last)
                """);
            await identity.Database.MigrateAsync();
            Assert.Equal(expected, await ReadAsync("user_sign_ins"));

            await migrator.MigrateAsync(Before);
            Assert.Equal(expected, await ReadAsync("users"));
        }
        finally
        {
            await Factory.ExecuteAsync($"drop database {name} with (force)");
        }

        async Task<string> ReadAsync(string table)
        {
            await using NpgsqlConnection open = new(connection);
            await open.OpenAsync();
            await using NpgsqlCommand command = new($"""
                select string_agg(concat_ws('|', "AccessFailedCount", "LockoutEnd" at time zone 'utc', "LastSignInAt" at time zone 'utc'), ',' order by "Id")
                from identity.{table} where "Id" <= '00000000-0000-0000-0000-000000000002'
                """, open);
            return (string)(await command.ExecuteScalarAsync())!;
        }
    }
}
