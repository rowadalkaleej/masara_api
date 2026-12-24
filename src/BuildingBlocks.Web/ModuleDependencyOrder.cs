namespace BuildingBlocks.Web;

/// <summary>
/// The order module schemas must be migrated in, so a module's cross-schema foreign key never references
/// a table that does not exist yet (for example <c>organization.branch_staff.user_id → identity.users</c>
/// requires <c>identity</c> first). This is the single place that order is recorded in code.
///
/// <para><c>shared</c> is always first: it owns <c>outbox_messages</c>, <c>inbox_messages</c> and
/// <c>audit_logs</c>, which every module writes to.</para>
///
/// <para>When adding a module, append it unless one of the existing schemas will point a foreign key
/// INTO it; in that case insert it before the first such schema. Never reorder past an existing
/// dependency. It is the foreign-key graph, never the arrival order, that decides.</para>
/// </summary>
public static class ModuleDependencyOrder
{
    public static readonly IReadOnlyList<string> SchemaOrder =
    [
        "shared",
        "identity",
        "organization",
        "configuration",
        "catalog",
        "education",
        "students",
        "diagnosis",
        "notifications",
        "iep",
        "conversations",
    ];
}
