using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using BuildingBlocks.Pagination;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SharedKernel;

namespace BuildingBlocks.Auditing;

/// <summary>One row of the entity change audit (<c>shared.audit_logs</c>), as history tabs show it.</summary>
/// <param name="IsActorHidden">Somebody made the change whose account the reader cannot open. Only the history of a record in a branch hides them, so an
/// answer says it only when it is true. Without it, a row that names nobody was made by the platform itself.</param>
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
    IReadOnlyList<string> ChangedColumns,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsActorHidden = false);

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

    /// <summary>The same page without who made a change, where <paramref name="visibleAmong"/> leaves them out. It is asked once, with everybody of the page.
    /// The id goes from the values too: a new record says who created it.</summary>
    public static async Task<PageResponse<AuditEntry>> HidingActorsAsync(
        this Task<PageResponse<AuditEntry>> reading,
        Func<IReadOnlyCollection<Guid>, CancellationToken, Task<IReadOnlySet<Guid>>> visibleAmong,
        CancellationToken ct = default)
    {
        PageResponse<AuditEntry> page = await reading;
        HashSet<Guid> actors = [.. page.Items.Select(ActorOf).OfType<Guid>()];
        IReadOnlySet<Guid> visible = actors.Count == 0 ? actors : await visibleAmong(actors, ct);
        HashSet<string> hidden = [.. actors.Where(a => !visible.Contains(a)).Select(a => a.ToString())];
        return page with { Items = [.. page.Items.Select(Hide)] };

        AuditEntry Hide(AuditEntry entry)
        {
            entry = entry with { OldValues = Without(entry.OldValues, hidden), NewValues = Without(entry.NewValues, hidden) };
            bool isByNobody = entry.UserId is null && entry.UserEmail is null;
            return isByNobody || ActorOf(entry) is { } actor && visible.Contains(actor)
                ? entry
                : entry with { UserId = null, UserEmail = null, IsActorHidden = true };
        }
    }

    private static Guid? ActorOf(AuditEntry entry) => Guid.TryParse(entry.UserId, out Guid id) ? id : null;

    private static JsonElement? Without(JsonElement? values, HashSet<string> hidden)
    {
        if (hidden.Count == 0 || values is not { ValueKind: JsonValueKind.Object } given)
        {
            return values;
        }

        JsonObject left = JsonObject.Create(given)!;
        foreach (string name in given.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String && hidden.Contains(p.Value.GetString()!)).Select(p => p.Name))
        {
            left[name] = AuditRedaction.RedactedValue;
        }

        return JsonSerializer.SerializeToElement(left);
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
