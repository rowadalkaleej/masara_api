using Npgsql;

namespace Integration.Tests;

/// <summary>No foreign key leaves its module's schema (architecture rule 9), read from the migrated database. A module keeps
/// the id of another module's row, and checks it through that module's Contracts.</summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Lists")]
public sealed class SchemaBoundaryTests(ApiFactory factory)
{
    [Fact]
    public async Task NoForeignKey_PointsToAnotherSchema()
    {
        await using NpgsqlConnection connection = await OpenAsync();

        Assert.Empty(await CrossSchemaKeysAsync(connection));
    }

    [Fact]
    public async Task AForeignKeyToAnotherSchema_IsFound()
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
        await using (NpgsqlCommand command = new(
            """create schema probe; create table probe.rows (id uuid constraint fk_probe references identity.users ("Id"))""", connection))
        {
            await command.ExecuteNonQueryAsync();
        }

        Assert.Equal(["probe.rows -> identity.users (fk_probe)"], await CrossSchemaKeysAsync(connection));

        await transaction.RollbackAsync();
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        // Building the host migrates the database.
        using HttpClient client = factory.CreateClient();
        NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<List<string>> CrossSchemaKeysAsync(NpgsqlConnection connection)
    {
        await using NpgsqlCommand command = new(
            """
            select a.relnamespace::regnamespace || '.' || a.relname || ' -> ' || b.relnamespace::regnamespace || '.' || b.relname || ' (' || k.conname || ')'
            from pg_constraint k join pg_class a on a.oid = k.conrelid join pg_class b on b.oid = k.confrelid
            where k.contype = 'f' and a.relnamespace <> b.relnamespace
            order by 1
            """,
            connection);
        List<string> keys = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            keys.Add(reader.GetString(0));
        }

        return keys;
    }
}
