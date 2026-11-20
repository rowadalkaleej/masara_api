namespace Configuration.Domain.Settings;

/// <summary>A level in Global → Company → Branch, as stored.</summary>
internal enum ScopeLevel
{
    Global = 0,
    Company = 1,
    Branch = 2,
}

/// <summary>
/// A stored value of one setting at one level (<c>configuration.setting_values</c>): Global (no scope id), a
/// company, or a branch. A Company or Branch value is an override; removing it restores inheritance.
/// </summary>
internal sealed class SettingValue
{
    // EF Core.
    private SettingValue()
    {
    }

    public Guid Id { get; private set; }
    public string DefinitionKey { get; private set; } = string.Empty;
    public ScopeLevel ScopeLevel { get; private set; }
    public Guid? ScopeId { get; private set; }

    /// <summary>JSON.</summary>
    public string Value { get; private set; } = "null";

    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>: the <c>If-Match</c> token of a change.</summary>
    public uint Version { get; private set; }

    public static SettingValue Create(string key, ScopeLevel level, Guid? scopeId, string json, Guid? by, DateTimeOffset now)
    {
        bool isGlobal = level == ScopeLevel.Global;
        if (isGlobal == scopeId.HasValue)
        {
            throw new ArgumentException("A Global value has no scope id; a Company or Branch value has one.", nameof(scopeId));
        }

        return new SettingValue
        {
            Id = Guid.CreateVersion7(),
            DefinitionKey = key,
            ScopeLevel = level,
            ScopeId = scopeId,
            Value = json,
            UpdatedAt = now,
            UpdatedBy = by,
        };
    }

    public void Set(string json, Guid? by, DateTimeOffset now)
    {
        Value = json;
        UpdatedBy = by;
        UpdatedAt = now;
    }
}
