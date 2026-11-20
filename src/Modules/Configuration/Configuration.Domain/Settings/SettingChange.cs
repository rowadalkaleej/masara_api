namespace Configuration.Domain.Settings;

internal enum SettingChangeType
{
    GlobalUpdated,
    OverrideSet,
    OverrideUpdated,
    OverrideRemoved,
}

/// <summary>
/// One change of a stored value (BR-CFG-008, <c>configuration.setting_changes</c>): the level's own old and new
/// value, not the effective ones. Values of a sensitive setting are not kept (<see cref="Masked"/>). Written in
/// the same transaction as the change; never updated or deleted.
/// </summary>
internal sealed class SettingChange
{
    // EF Core.
    private SettingChange()
    {
    }

    public Guid Id { get; private set; }
    public string DefinitionKey { get; private set; } = string.Empty;
    public string Category { get; private set; } = string.Empty;
    public ScopeLevel ScopeLevel { get; private set; }
    public Guid? ScopeId { get; private set; }
    public SettingChangeType ChangeType { get; private set; }
    public string? OldValue { get; private set; }
    public string? NewValue { get; private set; }
    public bool Masked { get; private set; }
    public Guid? ChangedBy { get; private set; }
    public string? ChangedByEmail { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }

    public static SettingChange Record(
        string key, string category, ScopeLevel level, Guid? scopeId, string? oldValue, string? newValue, bool sensitive,
        Guid? by, string? byEmail, DateTimeOffset at) => new()
        {
            Id = Guid.CreateVersion7(),
            DefinitionKey = key,
            Category = category,
            ScopeLevel = level,
            ScopeId = scopeId,
            ChangeType = level == ScopeLevel.Global ? SettingChangeType.GlobalUpdated
                : newValue is null ? SettingChangeType.OverrideRemoved
                : oldValue is null ? SettingChangeType.OverrideSet
                : SettingChangeType.OverrideUpdated,
            OldValue = sensitive ? null : oldValue,
            NewValue = sensitive ? null : newValue,
            Masked = sensitive,
            ChangedBy = by,
            ChangedByEmail = byEmail,
            ChangedAt = at,
        };
}
