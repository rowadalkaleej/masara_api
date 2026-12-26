using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Integration.Tests;

/// <summary>
/// The program of this project, which <c>scripts/test-parts</c> starts. It makes a database for each part of the tests, on
/// a PostgreSQL container of its own or on the server that <c>MASARA_TEST_CONNECTION</c> names, and prints their connection
/// strings as one line of JSON. When its input closes, it ends the parts that still run and removes what it made. The input
/// closes however the runner ends, so nothing stays behind.
/// </summary>
internal static class TestDatabases
{
    /// <summary>Npgsql opens at most this many connections for one connection string.</summary>
    private const int MostConnections = 100;

    /// <summary>Tests that make a database of their own connect to it outside the pool of their part.</summary>
    private const int OutsideThePool = 4;

    /// <summary>A part has used 14 at the same time, so with fewer than this it could run out of them.</summary>
    private const int FewestConnections = 20 + OutsideThePool;

    /// <summary>Arguments: the number of databases, a name for them, and the folder of the run, which is removed too.</summary>
    public static async Task<int> Main(string[] args)
    {
        int count = int.Parse(args[0], CultureInfo.InvariantCulture);
        Dictionary<int, Process> parts = [];
        using CancellationTokenSource ending = new();
        var input = Task.Run(() => ReadInput(parts, ending));
        PostgreSqlContainer? container = null;
        string? server = Environment.GetEnvironmentVariable("MASARA_TEST_CONNECTION");
        List<string> created = [];
        List<string> problems = [];
        try
        {
            if (string.IsNullOrEmpty(server))
            {
                container = new PostgreSqlBuilder(ApiFactory.PostgresImage)
                    .WithLogger(NullLogger.Instance)
                    .WithCommand("-c", $"max_connections={count * MostConnections + 10}")
                    .Build();
                await container.StartAsync(ending.Token);
                server = container.GetConnectionString();
            }

            int poolSize = await CreateAsync(server, count, args[1], created, ending.Token);
            Print(new
            {
                connections = created.Select(name =>
                    new NpgsqlConnectionStringBuilder(server) { Database = name, MaxPoolSize = poolSize }.ConnectionString),
            });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            problems.Add(e.Message);
            Print(new { problems });
            problems.Clear();
        }
        catch (OperationCanceledException)
        {
            // The runner has ended already. What was made until now is removed below.
        }

        await AttemptAsync("read what the runner says", () => input);
        foreach (Process part in parts.Values)
        {
            await AttemptAsync($"end process {part.Id}", async () =>
            {
                part.Kill(entireProcessTree: true);
                await part.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            });
        }

        if (container is not null)
        {
            await AttemptAsync("remove the PostgreSQL container", () => container.DisposeAsync().AsTask());
        }
        else
        {
            foreach (string name in created)
            {
                await DropPartAsync(server!, name, AttemptAsync);
            }
        }

        await AttemptAsync($"remove the folder {args[2]}", () => RemoveFolderAsync(args[2]));
        Print(new { problems });
        return problems.Count == 0 ? 0 : 1;

        async Task AttemptAsync(string what, Func<Task> remove)
        {
            try
            {
                await remove();
            }
            catch (Exception e)
            {
                problems.Add($"Could not {what}: {e.Message}");
            }
        }
    }

    /// <summary>A line says that the process of a part has "started" or "ended", and its id. Only the processes that still run
    /// are kept, because the system gives the id of one that ended to another program.</summary>
    private static void ReadInput(Dictionary<int, Process> parts, CancellationTokenSource ending)
    {
        try
        {
            while (Console.ReadLine() is { } line)
            {
                string[] words = line.Split(' ');
                int id = int.Parse(words[1], CultureInfo.InvariantCulture);
                if (words[0] == "ended")
                {
                    parts.Remove(id);
                    continue;
                }

                try
                {
                    parts[id] = Process.GetProcessById(id);
                }
                catch (ArgumentException)
                {
                    // It has ended already.
                }
            }
        }
        finally
        {
            ending.Cancel();
        }
    }

    /// <summary>Adds each name to <paramref name="created"/> once the database is made: one that was there before is never
    /// dropped. Answers with the size of each part's connection pool.</summary>
    private static async Task<int> CreateAsync(string server, int count, string name, List<string> created, CancellationToken ct)
    {
        await using NpgsqlConnection connection = new(new NpgsqlConnectionStringBuilder(server) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(ct);
        int room = await RoomAsync(connection, ct);
        if (room < count * FewestConnections)
        {
            throw new InvalidOperationException(
                $"The server has room for {room} more connections, and each part needs {FewestConnections}. Run fewer parts, or raise its max_connections.");
        }

        for (int part = 1; part <= count; part++)
        {
            string database = $"{name}_{part}";
            await using NpgsqlCommand create = new($"create database {database}", connection);
            // Not cancelled half-way: it would be unknown whether the database is there.
            await create.ExecuteNonQueryAsync(CancellationToken.None);
            created.Add(database);
            ct.ThrowIfCancellationRequested();
        }

        return Math.Min(room / count - OutsideThePool, MostConnections);
    }

    private static async Task<int> RoomAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await using NpgsqlCommand command = new(
            """
            select current_setting('max_connections')::int - current_setting('superuser_reserved_connections')::int
                - (select count(*)::int from pg_stat_activity where backend_type = 'client backend')
            """,
            connection);
        return (int)(await command.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Drops the database of a part, and those that its tests made with <see cref="TestApi.WithOwnDatabaseAsync"/> and
    /// could not drop. Each step is an <paramref name="attempt"/>, so one that fails does not stop the others.</summary>
    internal static async Task DropPartAsync(string server, string name, Func<string, Func<Task>, Task> attempt)
    {
        // First, because it ends the connections of the part: the server may still be making a database for a test that was
        // killed, and that one would not be in the list yet.
        await attempt($"drop the database {name}", () => DropAsync(server, name));
        List<string> ofTests = [];
        await attempt($"find the databases that the tests of {name} made", async () => ofTests = await OfTestsAsync(server, name));
        foreach (string database in ofTests)
        {
            await attempt($"drop the database {database}", () => DropAsync(server, database));
        }
    }

    internal static async Task DropAsync(string server, string name)
    {
        await using NpgsqlConnection connection = await OpenAsync(server);
        await using NpgsqlCommand drop = new($"drop database if exists {Quoted(name)} with (force)", connection)
        {
            // PostgreSQL first writes to disk what waits in memory, also for its other databases. On a busy computer that has
            // taken 89 seconds, and a command gives up after 30.
            CommandTimeout = 180,
        };
        await drop.ExecuteNonQueryAsync();
    }

    internal static string Quoted(string name)
    {
        using NpgsqlCommandBuilder builder = new();
        return builder.QuoteIdentifier(name);
    }

    private static async Task<List<string>> OfTestsAsync(string server, string name)
    {
        await using NpgsqlConnection connection = await OpenAsync(server);
        await using NpgsqlCommand command = new("select datname from pg_database where starts_with(datname, @start)", connection);
        command.Parameters.AddWithValue("start", $"{name}_");
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        List<string> names = [];
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private static async Task<NpgsqlConnection> OpenAsync(string server)
    {
        NpgsqlConnection connection = new(new NpgsqlConnectionStringBuilder(server) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    /// <summary>Tries again for a while: Windows keeps the files of a process a moment longer than the process.</summary>
    private static async Task RemoveFolderAsync(string folder)
    {
        for (int attempt = 1; Directory.Exists(folder); attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (attempt < 40 && e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(250);
            }
        }
    }

    /// <summary>The runner may be gone, and then nobody reads this.</summary>
    private static void Print(object message)
    {
        try
        {
            Console.WriteLine(JsonSerializer.Serialize(message));
        }
        catch (IOException)
        {
            // What was made is still removed.
        }
    }
}
