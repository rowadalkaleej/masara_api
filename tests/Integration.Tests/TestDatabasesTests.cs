using Npgsql;

namespace Integration.Tests;

/// <summary>No database of a test stays on a server that also holds other databases.</summary>
[Collection(ApiCollection.Name)]
public sealed class TestDatabasesTests(ApiFactory factory)
{
    [Fact]
    public async Task ThePart_IsDroppedWithTheDatabasesOfItsTests_AndNoOther()
    {
        string run = $"drop_{Guid.NewGuid():N}";
        string[] all = [$"{run}_1", $"{run}_1_test", $"{run}_1_other_test", $"{run}_10", $"{run}x1_test"];
        try
        {
            foreach (string name in all)
            {
                await factory.ExecuteAsync($"create database {name}");
            }

            await TestDatabases.DropPartAsync(factory.ConnectionString, $"{run}_1", (_, drop) => drop());

            Assert.Equal([$"{run}_10", $"{run}x1_test"], await StartingWithAsync(run));
        }
        finally
        {
            foreach (string name in all)
            {
                await TestDatabases.DropAsync(factory.ConnectionString, name);
            }
        }
    }

    [Fact]
    public async Task TheDatabaseOfATest_IsNamedAfterItsPart_AndDroppedAfterIt()
    {
        string name = "";
        await factory.WithOwnDatabaseAsync(async connection =>
        {
            name = NameIn(connection);
            Assert.StartsWith(NameIn(factory.ConnectionString) + "_", name, StringComparison.Ordinal);
            Assert.Equal([name], await StartingWithAsync(name));
        });

        Assert.Empty(await StartingWithAsync(name));
    }

    [Fact]
    public async Task ATestThatFails_ShowsItsOwnError_AndItsDatabaseIsDropped()
    {
        string name = "";
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => factory.WithOwnDatabaseAsync(connection =>
        {
            name = NameIn(connection);
            throw new InvalidOperationException("of the test");
        }));

        Assert.Equal("of the test", error.Message);
        Assert.Empty(await StartingWithAsync(name));
    }

    [Fact]
    public async Task ATestThatFails_ShowsItsOwnError_AlsoWhenTheDropFails()
    {
        string name = "";
        try
        {
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => factory.WithOwnDatabaseAsync(async connection =>
            {
                name = NameIn(connection);
                // PostgreSQL does not drop a template.
                await factory.ExecuteAsync($"alter database {TestDatabases.Quoted(name)} is_template true");
                throw new InvalidOperationException("of the test");
            }));

            Assert.Equal("of the test", error.Message);
            Assert.Equal([name], await StartingWithAsync(name));
        }
        finally
        {
            await factory.ExecuteAsync($"alter database {TestDatabases.Quoted(name)} is_template false");
            await TestDatabases.DropAsync(factory.ConnectionString, name);
        }
    }

    private static string NameIn(string connection) => new NpgsqlConnectionStringBuilder(connection).Database!;

    private Task<string[]> StartingWithAsync(string start) => factory.ScalarAsync<string[]>(
        """select coalesce(array_agg(datname::text order by datname collate "C"), '{}') from pg_database where starts_with(datname, @start)""",
        ("start", start));
}
