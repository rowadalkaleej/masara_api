namespace Configuration.Domain.Settings;

/// <summary>
/// A setting definition as synced from code at start-up (<c>configuration.setting_definitions</c>). The code
/// declaration is the source of truth; this row exists so stored values have a foreign key, history can name
/// a removed setting, and a key no provider declares any more is kept (invisible) with its values.
/// </summary>
internal sealed class SettingDefinition
{
    public const int KeyMaxLength = 100;
    public const string KeyPattern = "^[a-z]+(\\.[a-zA-Z0-9]+)+$";

    // EF Core.
    private SettingDefinition()
    {
    }

    public string Key { get; private set; } = string.Empty;
    public string Category { get; private set; } = string.Empty;
    public string Module { get; private set; } = string.Empty;
    public string ValueType { get; private set; } = string.Empty;

    /// <summary>JSON; null when the setting has no default.</summary>
    public string? DefaultValue { get; private set; }

    /// <summary>JSON object of the validation rules.</summary>
    public string? Constraints { get; private set; }

    /// <summary>Flags: 1 Company, 2 Branch.</summary>
    public short OverridableAt { get; private set; }

    public string EditableFrom { get; private set; } = string.Empty;
    public bool IsSensitive { get; private set; }
    public bool IsVisible { get; private set; }
    public int DisplayOrder { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static SettingDefinition Create(string key) => new() { Key = key, IsVisible = true };

    /// <summary>Copies the declared rules; returns whether anything changed (so an unchanged start-up writes nothing).</summary>
    public bool Apply(
        string category, string module, string valueType, string? defaultValue, string? constraints, short overridableAt,
        string editableFrom, bool isSensitive, int displayOrder, DateTimeOffset now)
    {
        bool changed = Category != category || Module != module || ValueType != valueType
            || DefaultValue != defaultValue || Constraints != constraints || OverridableAt != overridableAt
            || EditableFrom != editableFrom || IsSensitive != isSensitive || DisplayOrder != displayOrder || !IsVisible;
        if (!changed)
        {
            return false;
        }

        Category = category;
        Module = module;
        ValueType = valueType;
        DefaultValue = defaultValue;
        Constraints = constraints;
        OverridableAt = overridableAt;
        EditableFrom = editableFrom;
        IsSensitive = isSensitive;
        DisplayOrder = displayOrder;
        IsVisible = true;
        UpdatedAt = now;
        return true;
    }

    /// <summary>No provider declares the key any more: hide it, keep its values.</summary>
    public bool Hide(DateTimeOffset now)
    {
        if (!IsVisible)
        {
            return false;
        }

        IsVisible = false;
        UpdatedAt = now;
        return true;
    }
}
