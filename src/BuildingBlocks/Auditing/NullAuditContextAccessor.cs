namespace BuildingBlocks.Auditing;

/// <summary>
/// The fallback accessor: no ambient caller, ever. Registered by
/// <see cref="ModuleDbContextRegistration.AddModuleDbContext{TContext}"/> with <c>TryAdd</c>, so the
/// HTTP-backed implementation registered by <c>Api.AddApi</c> wins in the real host and this one only
/// takes effect where there is genuinely no request pipeline.
/// </summary>
internal sealed class NullAuditContextAccessor : IAuditContextAccessor
{
    public AuditContext GetCurrent() => AuditContext.None;
}
