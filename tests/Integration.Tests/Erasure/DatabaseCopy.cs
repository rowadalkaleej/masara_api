namespace Integration.Tests.Erasure;

/// <summary>All rows of the database as they are now, to put them back as a restored backup would. It lies in a schema of its own, which goes in the end.</summary>
internal sealed class DatabaseCopy : IAsyncDisposable
{
    private const string EachTable = """
        select table_schema, table_name, format('backup_copy.%I', table_schema || '.' || table_name) as copy from information_schema.tables
        where table_type = 'BASE TABLE' and table_name <> '__EFMigrationsHistory' and table_schema in
            ('shared', 'identity', 'organization', 'configuration', 'catalog', 'education', 'students', 'diagnosis', 'notifications', 'iep', 'conversations')
        """;

    private readonly ApiFactory factory;

    private DatabaseCopy(ApiFactory factory) => this.factory = factory;

    public static async Task<DatabaseCopy> TakeAsync(ApiFactory factory)
    {
        await factory.ExecuteAsync($"""
            drop schema if exists backup_copy cascade;
            create schema backup_copy;
            do $$
            declare t record;
            begin
                for t in {EachTable} loop
                    execute format('create table %s as table %I.%I', t.copy, t.table_schema, t.table_name);
                end loop;
            end $$
            """);
        return new DatabaseCopy(factory);
    }

    /// <summary>In one transaction, and without the checks of the foreign keys: what is put back is whole. Rows that the database numbered keep their numbers.</summary>
    public Task RestoreAsync() => factory.ExecuteAsync($"""
        do $$
        declare t record;
        begin
            set local session_replication_role = replica;
            for t in {EachTable} loop
                execute format('delete from %I.%I', t.table_schema, t.table_name);
                execute format('insert into %I.%I overriding system value select * from %s', t.table_schema, t.table_name, t.copy);
            end loop;
        end $$
        """);

    public async ValueTask DisposeAsync() => await factory.ExecuteAsync("drop schema if exists backup_copy cascade");
}
