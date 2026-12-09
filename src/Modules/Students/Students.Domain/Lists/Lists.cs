using SharedKernel;

namespace Students.Domain.Lists;

/// <summary>A country, used as a nationality and as a birth country (students plan S17). Seeded from the ISO 3166
/// list with Arabic and English names; Saudi Arabia comes first.</summary>
internal sealed class Nationality : IAuditable
{
    public Guid Id { get; init; }

    /// <summary>ISO 3166-1 alpha-2, upper case.</summary>
    public string Code { get; init; } = string.Empty;

    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public int Sequence { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A parent's education level (المستوى التعليمي, social research form).</summary>
internal sealed class EducationLevel : IAuditable
{
    public Guid Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public int Sequence { get; set; }
    public bool IsActive { get; set; } = true;
}
