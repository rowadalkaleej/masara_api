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

/// <summary>A mastery level of the term result notice (layout C), with the percent band printed on it.</summary>
internal sealed class MasteryLevel : IAuditable
{
    public Guid Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;

    /// <summary>The band's lower bound; the band runs up to the next level's bound.</summary>
    public decimal MinPercent { get; set; }

    public int Sequence { get; set; }
}

/// <summary>A general grade of the certificate (ممتاز, جيد جداً, …), chosen by the year average; <c>Points</c> is
/// the grading of layout A.</summary>
internal sealed class GeneralGrade : IAuditable
{
    public Guid Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public decimal MinPercent { get; set; }
    public decimal Points { get; set; }
    public int Sequence { get; set; }
}
