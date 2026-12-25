using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace BuildingBlocks.Definitions;

/// <summary>
/// Row locks on definitions, until the transaction of the command ends. Most references to a definition have no foreign key,
/// so a delete and a save that names the definition wait for each other here: the second one sees what the first did.
/// </summary>
public static class DefinitionLocks
{
    /// <summary>Keeps the definitions from being deleted, and hinders no edit of them. Call it before they are read: one that
    /// was deleted meanwhile is then not found.</summary>
    public static Task KeepDefinitionsAsync(this DbContext db, IEnumerable<Guid> ids, CancellationToken ct) =>
        LockAsync(db, [.. ids.Distinct()], "FOR KEY SHARE", ct);

    /// <summary>One change of the definition at a time, and none while something that names it is saved.</summary>
    public static Task LockDefinitionAsync(this DbContext db, Guid id, CancellationToken ct) => LockAsync(db, [id], "FOR UPDATE", ct);

    internal static string DefinitionsTable(this DbContext db)
    {
        IEntityType entity = db.Model.FindEntityType(typeof(ReferenceDefinition))!;
        return db.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
    }

    private static async Task LockAsync(DbContext db, Guid[] ids, string strength, CancellationToken ct)
    {
        if (ids.Length == 0)
        {
            return;
        }

        // Always in the same order, so that two commands never wait for each other.
        string sql = $$"""SELECT 1 FROM {{db.DefinitionsTable()}} WHERE "Id" = ANY ({0}) ORDER BY "Id" {{strength}}""";
        await db.Database.ExecuteSqlRawAsync(sql, [ids], ct);
    }
}
