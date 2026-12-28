using System.Globalization;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;

namespace BuildingBlocks.Erasure;

/// <summary>When something about a student changed last, as one module knows it. How long an applicant's data is kept counts from there (masara_docs, ADR 1).</summary>
public interface IStudentLastChange
{
    /// <summary>What is read, as <c>schema.table</c>.</summary>
    IReadOnlyList<string> Tables { get; }

    /// <summary>Those of them whose rows do not say when they changed. A student who has one is not sure.</summary>
    IReadOnlyList<string> TablesWithoutTime { get; }

    /// <summary>A student of whom the module has nothing is left out.</summary>
    Task<IReadOnlyList<LastChange>> GetAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}

/// <param name="At">Null when only rows without a time are there.</param>
/// <param name="IsSure">False when a row does not say when it changed, so that it can have been later.</param>
public sealed record LastChange(Guid StudentId, DateTimeOffset? At, bool IsSure);

/// <summary>What the model of a module does not say itself.</summary>
/// <param name="NotCounted">Tables with an id of the student that are not of their file.</param>
/// <param name="WithAnother">Tables without a time whose rows are only ever written together with one that has it.</param>
/// <param name="StudentTable">The table of the students themselves, in the module that has it.</param>
/// <param name="NamedByStudent">Tables that the row of the student names, with the column there.</param>
public sealed record StudentFileTables(
    IReadOnlyList<string>? NotCounted = null, IReadOnlyList<string>? WithAnother = null, string? StudentTable = null,
    IReadOnlyDictionary<string, string>? NamedByStudent = null);

/// <summary>
/// Follows the foreign keys of the module's own model from the student down, so a new table that hangs on one of these is read without anybody adding it. A
/// row says when it changed by its columns with a moment, and an audited one also by the audit log. The log is asked by the id of the row, for which it has an
/// index, and the tables are joined from the student on: the cost grows with the rows of these students and not with the log.
/// </summary>
internal sealed class StudentLastChange<TContext>(TContext db, StudentLastChangeQuery<TContext> query) : IStudentLastChange
    where TContext : DbContext
{
    public IReadOnlyList<string> Tables => query.Of(db.Model).Tables;

    public IReadOnlyList<string> TablesWithoutTime => query.Of(db.Model).TablesWithoutTime;

    public async Task<IReadOnlyList<LastChange>> GetAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. studentIds.Distinct()];
        if (ids.Length == 0)
        {
            return [];
        }

        await AmbientTransactions.EnlistAsync(db, ct);
        return await db.Database.SqlQueryRaw<LastChange>(query.Of(db.Model).Sql, ids).ToListAsync(ct);
    }
}

/// <summary>The query, built once from the model.</summary>
internal sealed class StudentLastChangeQuery<TContext>(StudentFileTables options)
    where TContext : DbContext
{
    private readonly Lock building = new();
    private StudentLastChangeSql? built;

    public StudentLastChangeSql Of(IModel model)
    {
        lock (building)
        {
            return built ??= StudentLastChangeSql.Build(model, options);
        }
    }
}

internal sealed record StudentLastChangeSql(string Sql, IReadOnlyList<string> Tables, IReadOnlyList<string> TablesWithoutTime)
{
    private const string StudentId = "StudentId";
    private const string AnonymousStudentId = "AnonymousStudentId";
    private const string SharedSchema = "shared";

    /// <summary>A way from the students to a table: the joins, each by one key, and what the row of the table is called at their end. It starts with the students,
    /// so that no table has to be read as a whole.</summary>
    private sealed record Way(string Joins, int Length)
    {
        public static Way Start { get; } = new("unnest({0}) s(id)", 0);

        private string Row => "t" + Length.ToString(CultureInfo.InvariantCulture);

        public Way To(IEntityType entity, string column, string value)
        {
            Way longer = new(Joins, Length + 1);
            return longer with { Joins = $"{Joins} JOIN {TableOf(entity)} {longer.Row} ON {longer.Column(column)} = {value}" };
        }

        public string Column(string name) => $"{Row}.\"{name}\"";
    }

    public static StudentLastChangeSql Build(IModel model, StudentFileTables options)
    {
        IEntityType[] all = [.. model.GetEntityTypes().Where(e => e.GetTableName() is not null && e.GetSchema() != SharedSchema && !Named(options.NotCounted, e))];
        Dictionary<IEntityType, Way[]> followed = Follow(all, options);
        List<string> parts = [];
        List<string> withoutTime = [];
        foreach ((IEntityType entity, Way[] ways) in followed.OrderBy(f => NameOf(f.Key), StringComparer.Ordinal))
        {
            string[] times = [.. entity.GetProperties().Where(p => p.ClrType == typeof(DateTimeOffset) || p.ClrType == typeof(DateTimeOffset?)).Select(ColumnOf)];
            string[]? auditedBy = AuditedKeyOf(entity);
            // A column that says when is null as long as it has not happened, so without the log it is enough only when one of them is always there.
            bool saysWhen = auditedBy is not null || entity.GetProperties().Any(p => p.ClrType == typeof(DateTimeOffset)) || Named(options.WithAnother, entity);
            if (!saysWhen)
            {
                withoutTime.Add(NameOf(entity));
            }

            // A row that is found by two ways is read twice, which changes nothing in the latest one.
            foreach (Way way in ways)
            {
                string at = times.Length == 0 ? "NULL::timestamptz" : $"greatest({string.Join(", ", times.Select(way.Column))})";
                parts.Add($"SELECT s.id, {at} AS at, {(saysWhen ? "true" : "false")} AS sure FROM {way.Joins}");
                if (auditedBy is not null)
                {
                    string key = string.Join(" || ',' || ", auditedBy.Select(k => way.Column(k) + "::text"));
                    parts.Add($"SELECT s.id, a.timestamp, true FROM {way.Joins} JOIN shared.audit_logs a ON a.entity_name = '{entity.ClrType.Name}' AND a.entity_id = {key}");
                }
            }
        }

        string sql = parts.Count == 0
            ? throw new InvalidOperationException("No table of this module leads to a student.")
            : $"SELECT c.id AS \"StudentId\", max(c.at) AS \"At\", bool_and(c.sure) AS \"IsSure\" FROM ({string.Join(" UNION ALL ", parts)}) c GROUP BY c.id";
        return new StudentLastChangeSql(sql, [.. followed.Keys.Select(NameOf).Distinct().Order(StringComparer.Ordinal)], withoutTime);
    }

    /// <summary>The tables that lead to the student, each with its ways.</summary>
    private static Dictionary<IEntityType, Way[]> Follow(IEntityType[] all, StudentFileTables options)
    {
        Dictionary<IEntityType, Way[]> followed = [];
        IEntityType? students = all.SingleOrDefault(e => e.GetTableName() == options.StudentTable);
        foreach (IEntityType entity in all)
        {
            if (entity == students)
            {
                followed.Add(entity, [Way.Start.To(entity, "Id", "s.id")]);
            }
            else if (students is not null && options.NamedByStudent?.TryGetValue(entity.GetTableName()!, out string? column) == true)
            {
                Way student = Way.Start.To(students, "Id", "s.id");
                followed.Add(entity, [student.To(entity, "Id", student.Column(column))]);
            }
            else if (OwnOf(entity).Any(p => !p.IsNullable))
            {
                followed.Add(entity, OwnWaysOf(entity));
            }
        }

        // Round by round, so that each table takes the shortest way.
        for (IEntityType[] next = Next(); next.Length > 0; next = Next())
        {
            Dictionary<IEntityType, Way[]> found = next.ToDictionary(e => e, WaysOf);
            foreach ((IEntityType entity, Way[] ways) in found)
            {
                followed.Add(entity, ways);
            }
        }

        return followed;

        IEntityType[] Next() => [.. all.Where(e => !followed.ContainsKey(e) && IsReady(e))];

        // A row can hang on one of several others, or name the student only sometimes. It waits until all of these are known, so that none is left out.
        bool IsReady(IEntityType e) => (KeysOf(e).Any() || OwnOf(e).Any())
            && (KeysOf(e).Any(k => k.IsRequired) || e.GetForeignKeys().All(k => followed.ContainsKey(k.PrincipalEntityType) || !Leads(k.PrincipalEntityType, [e])));

        Way[] WaysOf(IEntityType e) =>
        [
            .. OwnWaysOf(e),
            .. KeysOf(e).SelectMany(k => followed[k.PrincipalEntityType].Select(w => w.To(e, ColumnOf(k.Properties[0]), w.Column(ColumnOf(k.PrincipalKey.Properties[0]))))),
        ];

        // One that is always there is enough.
        IEnumerable<IForeignKey> KeysOf(IEntityType e)
        {
            IForeignKey[] keys = [.. e.GetForeignKeys().Where(k => k.PrincipalEntityType != e && k.Properties.Count == 1 && followed.ContainsKey(k.PrincipalEntityType))];
            return keys.Any(k => k.IsRequired) ? keys.Where(k => k.IsRequired).Take(1) : keys;
        }

        bool Leads(IEntityType e, HashSet<IEntityType> seen) => followed.ContainsKey(e)
            || seen.Add(e) && all.Contains(e) && (OwnOf(e).Any() || e.GetForeignKeys().Any(k => Leads(k.PrincipalEntityType, seen)));
    }

    private static IEnumerable<IProperty> OwnOf(IEntityType entity) =>
        entity.GetProperties().Where(p => p.Name.EndsWith(StudentId, StringComparison.Ordinal) && p.Name != AnonymousStudentId);

    private static Way[] OwnWaysOf(IEntityType entity) => [.. OwnOf(entity).Select(p => Way.Start.To(entity, ColumnOf(p), "s.id"))];

    /// <summary>The columns of the key, in the order in which the audit log joins them, or null when the entity is not audited or its key cannot be told from the
    /// row.</summary>
    private static string[]? AuditedKeyOf(IEntityType entity)
    {
        IReadOnlyList<IProperty> key = entity.FindPrimaryKey()?.Properties ?? [];
        return typeof(IAuditable).IsAssignableFrom(entity.ClrType) && key.Count > 0 && key.All(p => p.ClrType == typeof(Guid)) ? [.. key.Select(ColumnOf)] : null;
    }

    private static bool Named(IReadOnlyList<string>? tables, IEntityType entity) => tables?.Contains(entity.GetTableName()!) == true;

    private static string NameOf(IEntityType entity) => $"{entity.GetSchema()}.{entity.GetTableName()}";

    /// <summary>The key of an owned type has another name than its column in the table of its owner.</summary>
    private static string ColumnOf(IProperty property) => property.GetColumnName();

    private static string TableOf(IEntityType entity) => $"\"{entity.GetSchema()}\".\"{entity.GetTableName()}\"";
}

public static class StudentLastChangeRegistration
{
    /// <summary>For a module that keeps data of a student beside <see cref="StudentEraserRegistration.AddStudentErasers"/>.</summary>
    public static IServiceCollection AddStudentLastChange<TContext>(this IServiceCollection services, StudentFileTables? options = null)
        where TContext : DbContext =>
        services.AddSingleton(new StudentLastChangeQuery<TContext>(options ?? new StudentFileTables()))
            .AddScoped<IStudentLastChange, StudentLastChange<TContext>>();
}
