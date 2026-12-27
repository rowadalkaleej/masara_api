using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Erasure;

/// <summary>What the tables that all modules share hold of an erased student: the audit log and the outbox.</summary>
public static class SharedTraces
{
    private const string IdPattern = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";

    /// <summary>
    /// The entries about the student lose their old and new values, the names of what changed and their link to the row; who did what and when stays.
    /// Entries of the guardians who went also lose their e-mail, address and browser. Messages about the student go.
    /// <para>Rows that were removed long ago are found too: an entry names the row it belongs to, and that one the student.</para>
    /// </summary>
    public static async Task ClearTracesAsync(this DbContext db, StudentErasure erasure, CancellationToken ct)
    {
        string[] kept = [.. erasure.KeptLogs];
        string[] guardians = [.. erasure.Guardians.Select(g => g.UserId.ToString())];
        HashSet<string> ids = [.. erasure.Ids.Select(i => i.ToString())];

        // A person or a family can belong to another student as well. So their entries go by their own id only, and lead no further.
        for (string[] last = [.. ids]; last.Length > 0;)
        {
            string[] found = await db.Database.SqlQuery<string>($"""
                SELECT DISTINCT a.entity_id AS "Value" FROM shared.audit_logs a
                WHERE a.entity_id ~ {"^" + IdPattern + "$"} AND a.entity_name NOT IN ('Student', 'ApplicationUser', 'Family') AND NOT coalesce(a.module, '') = ANY({kept})
                    AND EXISTS (SELECT 1 FROM regexp_matches(concat_ws(' ', a.old_values, a.new_values), {IdPattern}, 'g') m WHERE m[1] = ANY({last}))
                """).ToArrayAsync(ct);
            last = [.. found.Where(ids.Add)];
        }

        string[] all = [.. ids];
        await db.Database.ExecuteSqlAsync($"""
            UPDATE shared.audit_logs a SET old_values = NULL, new_values = NULL, changed_columns = NULL, entity_id = NULL, request_path = NULL
            WHERE NOT coalesce(a.module, '') = ANY({kept})
                AND EXISTS (SELECT 1 FROM regexp_matches(
                    CASE WHEN a.entity_name IN ('Student', 'ApplicationUser', 'Family') THEN a.entity_id ELSE concat_ws(' ', a.entity_id, a.old_values, a.new_values) END,
                    {IdPattern}, 'g') m WHERE m[1] = ANY({all}))
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE shared.audit_logs a SET request_path = NULL
            WHERE a.request_path IS NOT NULL AND NOT coalesce(a.module, '') = ANY({kept})
                AND EXISTS (SELECT 1 FROM regexp_matches(lower(a.request_path), {IdPattern}, 'g') m WHERE m[1] = ANY({all}))
            """, ct);
        if (guardians.Length > 0)
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE shared.audit_logs SET old_values = NULL, new_values = NULL, changed_columns = NULL, entity_id = NULL, request_path = NULL
                WHERE entity_name = 'ApplicationUser' AND entity_id = ANY({guardians})
                """, ct);
            await db.Database.ExecuteSqlAsync($"""
                UPDATE shared.audit_logs SET user_email = NULL, ip_address = NULL, user_agent = NULL WHERE user_id = ANY({guardians})
                """, ct);
        }

        string[] named = [.. all, .. guardians];
        await db.Database.ExecuteSqlAsync($"""
            DELETE FROM shared.outbox_messages o
            WHERE EXISTS (SELECT 1 FROM regexp_matches(o.content::text, {IdPattern}, 'g') m WHERE m[1] = ANY({named}))
            """, ct);
    }
}
