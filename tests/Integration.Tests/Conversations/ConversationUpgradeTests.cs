using System.Text.Json;
using BuildingBlocks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Conversations;

/// <summary>What the migrations make of conversations that were there before. They run on a database of the test's own,
/// so the schema of the shared one is never touched.</summary>
public sealed class ConversationUpgradeTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task WhatWasThereBefore_IsLikeWhatIsMadeNow()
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

                await conversations.GetService<IMigrator>().MigrateAsync("20261224052153_InitialConversations");
                await RunAsync("""
                    insert into conversations.conversations ("Id", "StudentId", "Title", "OpenedBy", "OpenedAt", "LastMessageAt")
                    values ('00000000-0000-0000-0000-000000000001', gen_random_uuid(), 't', gen_random_uuid(), now(), now());
                    insert into conversations.participants ("Id", "ConversationId", "Position", "Source", "Permission", "Notification") values
                        ('00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000001', 0, 'guardians', 2, 2),
                        ('00000000-0000-0000-0000-000000000003', '00000000-0000-0000-0000-000000000001', 1, 'supervisors', 2, 1);
                    insert into conversations.messages ("Id", "ConversationId", "ParticipantId", "AuthorId", "Text", "SentAt")
                    values ('00000000-0000-0000-0000-000000000004', '00000000-0000-0000-0000-000000000001',
                        '00000000-0000-0000-0000-000000000002', gen_random_uuid(), 'old', now());
                    """);

                await conversations.GetService<IMigrator>().MigrateAsync("20261224063430_AttachmentsChangesAndAudit");
                await RunAsync("""
                    insert into conversations.attachments ("Id", "MessageId", "Position", "FileName", "ContentType", "Kind", "Size", "StorageKey") values
                        (gen_random_uuid(), '00000000-0000-0000-0000-000000000004', 1, 'b.png', 'image/png', 1, 1, 'k2'),
                        (gen_random_uuid(), '00000000-0000-0000-0000-000000000004', 0, 'a.pdf', 'application/pdf', 2, 1, 'k1');
                    insert into conversations.audit_entries ("Id", "ConversationId", "MessageId", "Action", "UserId", "At", "OldText")
                    values (gen_random_uuid(), '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000004', 2, gen_random_uuid(), now(), 'old');
                    """);
                await conversations.Database.MigrateAsync();
            }

            const string moderation = """select string_agg("Source" || ':' || "Moderation", ',' order by "Position") from conversations.participants""";
            const string visibility = """select string_agg("Source" || ':' || "Visibility", ',' order by "Position") from conversations.participants""";
            const string rest = """select string_agg("Source" || ':' || "Permission" || ':' || "Notification", ',' order by "Position") from conversations.participants""";
            const string added = """
                select count(*) from conversations.participants
                where "UserId" is not null or "AddedBy" is not null or "AddedAt" is not null or "RemovedBy" is not null or "RemovedAt" is not null
                """;
            const string positions = """select string_agg("Source" || ':' || "Position", ',' order by "Position") from conversations.participants""";
            const string state = """select "State"::int from conversations.messages""";
            using ConversationWorld w = await WorldAsync();
            JsonElement now = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
            Assert.Equal("Normal", Text(Messages(now)[0], "state"));
            Assert.Equal(await Factory.ScalarAsync<string>(moderation), await ReadAsync<string>(moderation));
            Assert.Equal(await Factory.ScalarAsync<string>(visibility), await ReadAsync<string>(visibility));
            Assert.Equal(await Factory.ScalarAsync<string>(rest), await ReadAsync<string>(rest));
            Assert.Equal(await Factory.ScalarAsync<string>(positions), await ReadAsync<string>(positions));
            Assert.Equal(0, await ReadAsync<long>(added));
            Assert.Equal(await Factory.ScalarAsync<int>(state), await ReadAsync<int>(state));
            Assert.Equal(["a.pdf", "b.png"], await ReadAsync<string[]>("""select "FileNames" from conversations.audit_entries"""));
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
