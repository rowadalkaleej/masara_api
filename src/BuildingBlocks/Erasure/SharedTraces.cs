using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Erasure;

/// <summary>What the tables that all modules share hold of an erased student: the audit log and the outbox.</summary>
public static class SharedTraces
{
    private const string IdPattern = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";

    /// <summary>Reading the log took a minute for a million entries.</summary>
    private static readonly TimeSpan LogTimeout = TimeSpan.FromMinutes(15);

    /// <summary>
    /// The entries about the student lose their old and new values, the names of what changed and their link to the row; who did what and when stays.
    /// Entries of the guardians who went also lose their e-mail, address and browser. Messages about the student go.
    /// <para>Rows that were removed long ago are found too: an entry names the row it belongs to, and that one the student.</para>
    /// </summary>
    public static async Task ClearTracesAsync(this DbContext db, StudentErasure erasure, CancellationToken ct)
    {
        int? timeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(LogTimeout);
        await ClearLogAsync(db, erasure, ct);
        db.Database.SetCommandTimeout(timeout);
    }

    private static async Task ClearLogAsync(DbContext db, StudentErasure erasure, CancellationToken ct)
    {
        string[] kept = [.. erasure.KeptLogs];
        string[] guardians = [.. erasure.Guardians.Select(g => g.UserId.ToString())];
        HashSet<string> ids = [.. erasure.Ids.Select(i => i.ToString())];

        // The log has no index on what is in the values, and it only grows. So it is read once, and all that follows asks what was found.
        await db.Database.ExecuteSqlAsync($"""
            DROP TABLE IF EXISTS pg_temp.erasure_mentions;
            CREATE TEMP TABLE erasure_mentions (audit_id uuid NOT NULL, leads_to text NULL, by_path boolean NOT NULL, mentioned text NOT NULL) ON COMMIT DROP
            """, ct);
        // A person or a family can belong to another student as well. So their entries go by their own id only, and lead no further.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO erasure_mentions
            SELECT a.id, CASE WHEN p.is_shared OR a.entity_id !~ {"^" + IdPattern + "$"} THEN NULL ELSE a.entity_id END, s.by_path, m[1]
            FROM shared.audit_logs a
            CROSS JOIN LATERAL (SELECT a.entity_name IN ('Student', 'ApplicationUser', 'Family') AS is_shared) p
            CROSS JOIN LATERAL (VALUES
                (false, CASE WHEN p.is_shared THEN a.entity_id ELSE concat_ws(' ', a.entity_id, a.old_values, a.new_values) END),
                (true, lower(a.request_path))) s(by_path, source)
            CROSS JOIN LATERAL regexp_matches(s.source, {IdPattern}, 'g') m
            WHERE NOT coalesce(a.module, '') = ANY({kept})
            """, ct);
        await db.Database.ExecuteSqlAsync($"ANALYZE erasure_mentions", ct);

        for (string[] last = [.. ids]; last.Length > 0;)
        {
            string[] found = await db.Database.SqlQuery<string>($"""
                SELECT DISTINCT e.leads_to AS "Value" FROM erasure_mentions e JOIN unnest({last}) l(id) ON l.id = e.mentioned
                WHERE NOT e.by_path AND e.leads_to IS NOT NULL
                """).ToArrayAsync(ct);
            last = [.. found.Where(ids.Add)];
        }

        string[] all = [.. ids];
        await db.Database.ExecuteSqlAsync($"""
            UPDATE shared.audit_logs SET old_values = NULL, new_values = NULL, changed_columns = NULL, entity_id = NULL, request_path = NULL
            WHERE id IN (SELECT e.audit_id FROM erasure_mentions e JOIN unnest({all}) l(id) ON l.id = e.mentioned WHERE NOT e.by_path)
                OR entity_name = 'ApplicationUser' AND entity_id = ANY({guardians})
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE shared.audit_logs SET request_path = NULL
            WHERE id IN (SELECT e.audit_id FROM erasure_mentions e JOIN unnest({all}) l(id) ON l.id = e.mentioned WHERE e.by_path)
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE shared.audit_logs SET user_email = NULL, ip_address = NULL, user_agent = NULL WHERE user_id = ANY({guardians})
            """, ct);

        string[] named = [.. all, .. guardians];
        await db.Database.ExecuteSqlAsync($"""
            DELETE FROM shared.outbox_messages o
            WHERE EXISTS (SELECT 1 FROM regexp_matches(o.content::text, {IdPattern}, 'g') m WHERE m[1] = ANY({named}))
            """, ct);
    }
}
