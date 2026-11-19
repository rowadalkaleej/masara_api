namespace BuildingBlocks.Auditing;

/// <summary>
/// What an audit row records. Three members, because three is exactly what the audit mechanism can
/// produce: <c>AuditSaveChangesInterceptor</c> maps <c>EntityState.Added/Modified/Deleted</c> and has
/// no other input. With an <c>internal AuditLog.Record</c> factory whose only call site is the
/// interceptor, a wrong value is unrepresentable rather than merely discouraged.
///
/// <para>Deliberately absent: <c>Read</c> (a read mutates nothing) and authentication events such as
/// failed sign-ins, which change no entity. Those belong to Identity's own login-attempt log.</para>
/// </summary>
public enum AuditAction
{
    None = 0,
    Create = 1,
    Update = 2,
    Delete = 3,
}
