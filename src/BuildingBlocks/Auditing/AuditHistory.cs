using System.Text.Json;
using BuildingBlocks.Pagination;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SharedKernel;

namespace BuildingBlocks.Auditing;

/// <summary>One row of the entity change audit (<c>shared.audit_logs</c>), as history tabs show it.</summary>
public sealed record AuditEntry(
    Guid Id,
    DateTimeOffset Timestamp,
    string Action,
    string EntityName,
    string? EntityId,
    string? Module,
    string? UserId,
    string? UserEmail,
    JsonElement? OldValues,
    JsonElement? NewValues,
    IReadOnlyList<string> ChangedColumns);

/// <summary>Reads the entity change audit for a history. A module reads it through its own context, and checks first who asks: a row says neither its
/// branch nor who may see it.</summary>
public static class AuditHistory
{
    /// <summary>The rows of one record. Another entity can have the same id: what Diagnosis keeps once for a student has the id of that student. So the rows
    /// are found by the entity and its module too, as <see cref="AuditSaveChangesInterceptor"/> writes them.</summary>
    public static IQueryable<AuditLog> AuditOf<TEntity>(this DbContext db, Guid id)
        where TEntity : class, IAuditable
    {
        IEntityType entity = db.Model.FindEntityType(typeof(TEntity))!;
        string name = entity.ClrType.Name;
        string? module = entity.GetSchema();
        string key = id.ToString();
        return db.Set<AuditLog>().AsNoTracking().Where(a => a.EntityName == name && a.EntityId == key && a.Module == module);
    }

    /// <summary>One page of the rows, the newest first.</summary>
    public static async Task<PageResponse<AuditEntry>> ToHistoryAsync(
        this IQueryable<AuditLog> rows, int requestedPage, int requestedSize, CancellationToken ct = default)
    {
        (int page, int pageSize) = PageResponse<AuditEntry>.Normalize(requestedPage, requestedSize);
        int total = await rows.CountAsync(ct);
        List<AuditLog> logs = PageWindow.TrySkip(page, pageSize, out int skip)
            ? await rows.OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id).Skip(skip).Take(pageSize).ToListAsync(ct)
            : [];
        return new PageResponse<AuditEntry>([.. logs.Select(ToEntry)], page, pageSize, total);
    }

    private static AuditEntry ToEntry(AuditLog log) => new(
        log.Id,
        log.Timestamp,
        log.Action.ToString(),
        log.EntityName,
        log.EntityId,
        log.Module,
        log.UserId,
        log.UserEmail,
        Parse(log.OldValues),
        Parse(log.NewValues),
        Parse(log.ChangedColumns) is { ValueKind: JsonValueKind.Array } columns
            ? [.. columns.EnumerateArray().Select(c => c.GetString() ?? string.Empty)]
            : []);

    private static JsonElement? Parse(string? json) => string.IsNullOrWhiteSpace(json) ? null : JsonElement.Parse(json);
}
