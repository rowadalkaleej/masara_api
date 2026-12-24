using BuildingBlocks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Conversations;

/// <summary>Since when the conversations wait that were there before that was written down. The migrations run on a database of
/// the test's own, so the schema of the shared one is never touched.</summary>
public sealed class InboxUpgradeTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task WhatWasThereBefore_WaitsSinceTheMessageThatCounts()
    {
        string name = "upgrade_" + Guid.NewGuid().ToString("N");
        string connection = new NpgsqlConnectionStringBuilder(Factory.ConnectionString) { Database = name, Pooling = false }.ConnectionString;
        await Factory.ExecuteAsync($"create database {name}");
        try
        {
            using (WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection", connection)))
            {
                await using AsyncServiceScope services = host.Services.CreateAsyncScope();
                DbContext conversations = services.ServiceProvider.GetServices<ModuleDbContextType>()
                    .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
                    .Single(c => c.Model.GetDefaultSchema() == "conversations");
                await conversations.GetService<IMigrator>().MigrateAsync("20261224133000_OrganizationAdministratorsRead");

                // Who wrote each message (g: a guardian, s: a Supervisor), one a day from the first of January.
                await RunAsync("""
                    create temp table old as select gen_random_uuid() as id, gen_random_uuid() as guardians, gen_random_uuid() as supervisors, *
                    from (values ('never answered', 1, 'gg'), ('asked again', 1, 'gsgg'), ('answered', 2, 'gsgss')) as o (title, status, messages);
                    insert into conversations.conversations ("Id", "StudentId", "Title", "OpenedBy", "OpenedAt", "LastMessageAt")
                    select id, gen_random_uuid(), title, gen_random_uuid(), '2026-01-01Z', '2026-01-01Z'::timestamptz + (length(messages) - 1) * interval '1 day' from old;
                    insert into conversations.participants ("Id", "ConversationId", "Position", "Source", "Permission", "Notification", "Moderation", "Visibility")
                    select guardians, id, 0, 'guardians', 2, 2, 0, 0 from old union all select supervisors, id, 1, 'supervisors', 2, 1, 0, 0 from old;
                    insert into conversations.messages ("Id", "ConversationId", "ParticipantId", "AuthorId", "Text", "SentAt", "State")
                    select gen_random_uuid(), id, case author when 'g' then guardians else supervisors end, gen_random_uuid(), 't',
                        '2026-01-01Z'::timestamptz + (day - 1) * interval '1 day', 1
                    from old, string_to_table(messages, null) with ordinality as m (author, day);
                    insert into conversations.inbox_entries ("ConversationId", "Kind", "Status") select id, 1, status from old;
                    """);
                await conversations.Database.MigrateAsync();
            }

            Assert.Equal(["answered: 5", "asked again: 3", "never answered: 1"], await ReadAsync<string[]>("""
                select array_agg("Title" || ': ' || extract(day from "WaitingSince" at time zone 'UTC') order by "Title")
                from conversations.inbox_entries join conversations.conversations on "Id" = "ConversationId"
                """));
        }
        finally
        {
            await Factory.ExecuteAsync($"drop database {name} with (force)");
        }

        async Task RunAsync(string sql)
        {
            await using NpgsqlConnection open = new(connection);
            await open.OpenAsync();
            await using NpgsqlCommand command = new(sql, open);
            await command.ExecuteNonQueryAsync();
        }

        async Task<T> ReadAsync<T>(string sql)
        {
            await using NpgsqlConnection open = new(connection);
            await open.OpenAsync();
            await using NpgsqlCommand command = new(sql, open);
            return (T)(await command.ExecuteScalarAsync())!;
        }
    }
}
